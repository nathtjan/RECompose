// SPDX-License-Identifier: AGPL-3.0-or-later
//
// The smart analysis features on synthetic audio: chroma of a chord, the onset envelope of
// a beat, and EBU R128 loudness against the Tech 3341 test signals.
#include "check.h"

#include "audio/click.h"
#include "audio/song.h"
#include "audio_features.h"

#include <algorithm>
#include <cmath>
#include <vector>

using namespace rec::features;

namespace
{
constexpr double pi = 3.14159265358979323846;

std::vector<float> sine (double rate, double seconds, double hz, double dbfs, double phase = 0)
{
    std::vector<float> x (static_cast<size_t> (seconds * rate));
    const double a = std::pow (10.0, dbfs / 20);
    for (size_t i = 0; i < x.size(); ++i)
        x[i] = static_cast<float> (a * std::sin (2 * pi * hz * static_cast<double> (i) / rate + phase));
    return x;
}

double lufs (const std::vector<float>& x, double rate) { return measureLoudness ({ x, x }, rate).integratedLufs; }
} // namespace

TEST ("features: chroma of an A major triad is A, C sharp and E")
{
    const double rate = 22050;
    std::vector<float> x (static_cast<size_t> (rate * 2), 0.0f);
    for (const double hz : { 220.0, 277.18, 329.63 })
    {
        const auto s = sine (rate, 2, hz, -12);
        for (size_t i = 0; i < x.size(); ++i)
            x[i] += s[i];
    }

    const auto frames = chromagram (x.data(), static_cast<int> (x.size()), rate);
    CHECK (frames.size() == 20);
    const auto& mid = frames[10];
    for (int pc = 0; pc < 12; ++pc)
    {
        const bool inChord = pc == 9 || pc == 1 || pc == 4;
        CHECK (inChord ? mid[static_cast<size_t> (pc)] > 0.3f : mid[static_cast<size_t> (pc)] < 0.05f);
    }
}

TEST ("features: the onset envelope peaks on each beat")
{
    const double rate = 22050;
    std::vector<float> x (static_cast<size_t> (rate * 8), 0.0f);
    for (int beat = 0; beat < 16; ++beat) // 120 BPM: a low thump every 0.5 s from 0.25 s
    {
        const auto start = static_cast<size_t> ((0.25 + beat * 0.5) * rate);
        for (int i = 0; i < static_cast<int> (0.1 * rate); ++i)
            x[start + static_cast<size_t> (i)] = static_cast<float> (0.5 * std::sin (2 * pi * 60 * i / rate) * std::exp (-i / (0.03 * rate)));
    }

    const auto env = onsetEnvelope (x.data(), static_cast<int> (x.size()), rate);
    CHECK (env.flux.size() == 800);
    CHECK (env.low.size() == 800);
    for (int beat = 1; beat < 15; ++beat)
    {
        const int at = 25 + beat * 50;
        const auto window = std::max_element (env.low.begin() + at - 10, env.low.begin() + at + 10);
        CHECK (std::abs (static_cast<int> (window - env.low.begin()) - at) <= 2);
        CHECK (*window > 5 * env.low[static_cast<size_t> (at + 25)]);
    }
}

TEST ("features: loudness of the EBU Tech 3341 sines")
{
    for (const double rate : { 44100.0, 48000.0 })
    {
        CHECK (std::abs (lufs (sine (rate, 20, 1000, -23), rate) + 23) < 0.1);
        CHECK (std::abs (lufs (sine (rate, 20, 1000, -33), rate) + 33) < 0.1);
    }
}

TEST ("features: loudness gating ignores the quiet parts (Tech 3341 case 3)")
{
    const double rate = 48000;
    auto x = sine (rate, 10, 1000, -36);
    const auto loud = sine (rate, 60, 1000, -23);
    x.insert (x.end(), loud.begin(), loud.end());
    const auto quiet = sine (rate, 10, 1000, -36);
    x.insert (x.end(), quiet.begin(), quiet.end());
    CHECK (std::abs (lufs (x, rate) + 23) < 0.1);

    const std::vector<float> silence (static_cast<size_t> (rate * 5), 0.0f);
    CHECK (lufs (silence, rate) <= -70);
}

TEST ("features: pitch follows a sung line and is silent in the gaps")
{
    const double rate = 11025;
    std::vector<float> x;
    for (const double hz : { 196.0, 0.0, 293.66, 440.0 }) // G3, a rest, D4, A4: half a second each, with a harmonic
    {
        for (int i = 0; i < static_cast<int> (rate / 2); ++i)
        {
            const double t = i / rate;
            x.push_back (hz == 0 ? 0.0f : static_cast<float> (0.3 * std::sin (2 * pi * hz * t) + 0.1 * std::sin (4 * pi * hz * t)));
        }
    }

    const auto track = pitchTrack (x.data(), static_cast<int> (x.size()), rate);
    CHECK (track.f0.size() >= 95);
    auto at = [&] (double sec) { return track.f0[static_cast<size_t> (sec * 50)]; };
    CHECK (std::abs (at (0.25) - 196) < 2);
    CHECK (at (0.75) == 0);
    CHECK (std::abs (at (1.25) - 293.66) < 2);
    CHECK (std::abs (at (1.75) - 440) < 3);
}

TEST ("tempo map: the click lands on the map's beats, not the steady grid (protocol 22)")
{
    rec::audio::Plan plan;
    plan.beatFrames = 24000; // 120 BPM at 48 kHz
    plan.beatsPerBar = 2;
    plan.beatList = { 0, 24000, 60000, 108000 }; // the beats slow down
    plan.firstBeat = 0;
    rec::audio::PlanSegment segment;
    segment.start = 0;
    segment.end = 200000;
    segment.click = true;
    plan.segments.push_back (segment);

    CHECK (rec::audio::beatFrame (plan, 2) == 60000);
    CHECK (rec::audio::beatFrame (plan, 4) == 156000); // after the list the last beat length carries on
    CHECK (std::abs (plan.beatPosition (84000) - 2.5) < 1e-9);

    std::vector<float> out (200000, 0.0f);
    rec::audio::renderClick (plan, 0, static_cast<int> (out.size()), 48000, out.data());
    auto sounds = [&] (int frame) { return std::abs (out[static_cast<size_t> (frame + 5)]) > 0.01f; };
    CHECK (sounds (0));
    CHECK (sounds (60000));
    CHECK (sounds (108000));
    CHECK (! sounds (48000)); // where 120 BPM would put beat 2
}

TEST ("features: the true peak finds a peak between the samples")
{
    const double rate = 48000;
    const auto x = sine (rate, 2, rate / 4, 0, pi / 4); // samples land at ±0.707
    float sampled = 0;
    for (const float v : x)
        sampled = std::max (sampled, std::abs (v));
    CHECK (sampled < 0.72f);
    CHECK (std::abs (measureLoudness ({ x }, rate).truePeakDb) < 0.5);
}
