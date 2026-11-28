// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Timecode and MIDI clock out (protocol 20, M11): labels with drop-frame, the LTC bits decoded back from the audio, MTC
// quarter-frames and full frames, clock ticks, and what a pause does.
#include "check.h"

#include "audio/song.h"
#include "audio/timecode.h"

#include <cmath>
#include <vector>

using namespace rec::audio;

namespace
{
constexpr double kRate = 48000.0;

Plan planOf (TcRate rate, double counter, double perFrame, std::int64_t frames)
{
    Plan plan;
    plan.timecode.rate = rate;
    plan.timecode.pieces.push_back ({ 0, frames, counter, perFrame, false });
    plan.beatFrames = 24000.0; // 120 bpm at 48 kHz
    plan.gridOrigin = 0.0;
    return plan;
}

// Decodes one frame of LTC that starts at `start`: a bit is a one when the signal flips in the middle of its cell.
TcLabel decodeFrame (const std::vector<float>& audio, std::int64_t start, double frameSamples, bool& ok)
{
    const double cell = frameSamples / 80.0;
    LtcWord bits {};
    for (int i = 0; i < 80; ++i)
    {
        const auto a = audio[static_cast<std::size_t> (start + static_cast<std::int64_t> ((i + 0.25) * cell))];
        const auto b = audio[static_cast<std::size_t> (start + static_cast<std::int64_t> ((i + 0.75) * cell))];
        bits[static_cast<std::size_t> (i)] = (a > 0) != (b > 0) ? 1 : 0;
    }

    static constexpr int sync[16] { 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1 };
    ok = true;
    for (int i = 0; i < 16; ++i)
        ok = ok && bits[static_cast<std::size_t> (64 + i)] == sync[i];

    const auto value = [&] (int at, int n) {
        int v = 0;
        for (int i = 0; i < n; ++i)
            v |= bits[static_cast<std::size_t> (at + i)] << i;
        return v;
    };
    return { value (48, 4) + 10 * value (56, 2), value (32, 4) + 10 * value (40, 3), value (16, 4) + 10 * value (24, 3), value (0, 4) + 10 * value (8, 2) };
}
} // namespace

TEST ("timecode: labels count frames and drop-frame skips labels, never frames")
{
    const auto at = [] (std::int64_t counter, TcRate rate) {
        const auto l = tcLabel (counter, rate);
        return std::vector<int> { l.h, l.m, l.s, l.f };
    };
    CHECK (at (108000, TcRate::fps30) == (std::vector<int> { 1, 0, 0, 0 }));
    CHECK (at (90000, TcRate::fps25) == (std::vector<int> { 1, 0, 0, 0 }));
    CHECK (at (1799, TcRate::fps2997drop) == (std::vector<int> { 0, 0, 59, 29 }));
    CHECK (at (1800, TcRate::fps2997drop) == (std::vector<int> { 0, 1, 0, 2 }));
    CHECK (at (17981, TcRate::fps2997drop) == (std::vector<int> { 0, 9, 59, 29 }));
    CHECK (at (17982, TcRate::fps2997drop) == (std::vector<int> { 0, 10, 0, 0 }));
    CHECK (at (107892, TcRate::fps2997drop) == (std::vector<int> { 1, 0, 0, 0 }));
}

TEST ("timecode: an LTC word has the sync word and an even number of ones, so every frame starts at the same polarity")
{
    for (const auto rate : { TcRate::fps24, TcRate::fps25, TcRate::fps2997drop, TcRate::fps30 })
        for (std::int64_t counter = 0; counter < 5000; counter += 37)
        {
            LtcWord word {};
            ltcWord (tcLabel (counter, rate), rate, word);
            int ones = 0;
            for (auto bit : word)
                ones += bit;
            CHECK (ones % 2 == 0);
            CHECK (word[78] == 0 && word[79] == 1 && word[64] == 0 && word[65] == 0);
        }
}

TEST ("timecode: rendered LTC decodes to the labels that were asked for, at 30, 25 and drop-frame")
{
    for (const auto rate : { TcRate::fps30, TcRate::fps25, TcRate::fps2997drop })
    {
        const double fps = tcFps (rate);
        const double frameSamples = kRate / fps;
        const std::int64_t start = rate == TcRate::fps25 ? 90000 : 107880; // an hour, or just before it (past a dropped minute at 29.97)
        std::vector<float> audio (static_cast<std::size_t> (kRate * 0.5), 0.0f);
        renderLtc (static_cast<double> (start), fps / kRate, rate, 0.5f, static_cast<int> (audio.size()), audio.data());

        for (int k = 0; k < 10; ++k)
        {
            bool ok = false;
            const auto label = decodeFrame (audio, static_cast<std::int64_t> (std::llround (k * frameSamples)), frameSamples, ok);
            const auto want = tcLabel (start + k, rate);
            CHECK (ok);
            CHECK (label.h == want.h && label.m == want.m && label.s == want.s && label.f == want.f);
        }
    }
}

TEST ("timecode: MTC sends a full frame on the first chunk and eight quarter-frames per two frames after it")
{
    TimecodeOut out;
    out.setSampleRate (kRate);
    out.configure (-1, -12.0f, true, false, true, TcWhilePaused::stops);
    const auto plan = planOf (TcRate::fps30, 108000.0, 30.0 / kRate, 96000);

    std::vector<float> buffer (48000, 0.0f);
    float* outputs[] { buffer.data() };
    int owner = 0;
    for (int chunk = 0; chunk < 10; ++chunk)
        out.advance (&owner, plan, chunk * 4800, 4800, outputs, 1, 0);

    TcMidi m;
    CHECK (out.queue().pop (m));
    CHECK (m.size == 10 && m.bytes[0] == 0xF0 && m.bytes[3] == 0x01 && m.bytes[4] == 0x01 && m.bytes[9] == 0xF7);
    CHECK ((m.bytes[5] & 0x1f) == 1 && m.bytes[5] >> 5 == 3); // 01 hours at 30 fps

    int quarter = 0, expectIndex = 0;
    while (out.queue().pop (m))
    {
        CHECK (m.bytes[0] == 0xF1 && m.size == 2);
        CHECK ((m.bytes[1] >> 4) == expectIndex);
        expectIndex = (expectIndex + 1) % 8;
        ++quarter;
    }
    CHECK (quarter == 120); // one second is 30 frames, four quarter-frames each
}

TEST ("timecode: a jump sends a new full frame and a repeat of the same chunk does too")
{
    TimecodeOut out;
    out.setSampleRate (kRate);
    out.configure (-1, -12.0f, true, false, true, TcWhilePaused::stops);
    const auto plan = planOf (TcRate::fps25, 90000.0, 25.0 / kRate, 480000);
    std::vector<float> buffer (4800, 0.0f);
    float* outputs[] { buffer.data() };
    int owner = 0;
    out.advance (&owner, plan, 0, 4800, outputs, 1, 0);
    out.advance (&owner, plan, 4800, 4800, outputs, 1, 0); // contiguous: no full frame
    out.advance (&owner, plan, 0, 4800, outputs, 1, 0);    // back to the start: a locate

    int fullFrames = 0;
    TcMidi m;
    while (out.queue().pop (m))
        fullFrames += m.size == 10 ? 1 : 0;
    CHECK (fullFrames == 2);
}

TEST ("timecode: MIDI clock starts at the top, ticks 24 per beat and stops with the transport")
{
    TimecodeOut out;
    out.setSampleRate (kRate);
    out.configure (-1, -12.0f, false, true, true, TcWhilePaused::stops);
    const auto plan = planOf (TcRate::fps30, 0.0, 30.0 / kRate, 480000);
    std::vector<float> buffer (4800, 0.0f);
    float* outputs[] { buffer.data() };
    int owner = 0;
    for (int chunk = 0; chunk < 10; ++chunk) // one second: two beats at 120 bpm
        out.advance (&owner, plan, chunk * 4800, 4800, outputs, 1, 0);
    out.idle (&owner, &plan, true, 48000, 4800, outputs, 1);

    TcMidi m;
    int starts = 0, ticks = 0, stops = 0;
    while (out.queue().pop (m))
    {
        CHECK (m.port == 1);
        starts += m.bytes[0] == 0xFA;
        ticks += m.bytes[0] == 0xF8;
        stops += m.bytes[0] == 0xFC;
    }
    CHECK (starts == 1);
    CHECK (ticks == 48);
    CHECK (stops == 1);
}

TEST ("timecode: resuming mid-song sends the song position and continue, not start")
{
    TimecodeOut out;
    out.setSampleRate (kRate);
    out.configure (-1, -12.0f, false, true, true, TcWhilePaused::stops);
    const auto plan = planOf (TcRate::fps30, 0.0, 30.0 / kRate, 480000);
    std::vector<float> buffer (4800, 0.0f);
    float* outputs[] { buffer.data() };
    int owner = 0;
    out.advance (&owner, plan, 96000, 4800, outputs, 1, 0); // two seconds in: four beats, sixteen sixteenths

    TcMidi m;
    CHECK (out.queue().pop (m) && m.bytes[0] == 0xF2 && m.bytes[1] == 16 && m.bytes[2] == 0);
    CHECK (out.queue().pop (m) && m.bytes[0] == 0xFB);
}

TEST ("timecode: LTC goes to the chosen channel only, and a pause is silent, repeats the frame or runs on, as asked")
{
    const auto plan = planOf (TcRate::fps30, 108000.0, 30.0 / kRate, 480000);
    const auto peakOf = [] (const std::vector<float>& v) {
        float p = 0;
        for (auto x : v)
            p = std::max (p, std::abs (x));
        return p;
    };

    for (const auto mode : { TcWhilePaused::stops, TcWhilePaused::repeatsLastFrame, TcWhilePaused::keepsRunning })
    {
        TimecodeOut out;
        out.setSampleRate (kRate);
        out.configure (1, -6.0f, false, false, true, mode);
        std::vector<float> a (4800, 0.0f), b (4800, 0.0f);
        float* outputs[] { a.data(), b.data() };
        int owner = 0;
        out.advance (&owner, plan, 0, 4800, outputs, 2, 0);
        CHECK (peakOf (a) < 1e-9f);                       // not the main channel
        CHECK (std::abs (peakOf (b) - 0.5012f) < 0.001f); // −6 dBFS

        std::fill (b.begin(), b.end(), 0.0f);
        out.idle (&owner, &plan, true, 4800, 4800, outputs, 2);
        if (mode == TcWhilePaused::stops)
            CHECK (peakOf (b) < 1e-9f);
        else
            CHECK (peakOf (b) > 0.4f);

        std::fill (b.begin(), b.end(), 0.0f);
        out.idle (&owner, &plan, false, 0, 4800, outputs, 2); // stopped: never any
        CHECK (peakOf (b) < 1e-9f);
    }
}

TEST ("timecode: the map finds its piece and the next one")
{
    TcMap map;
    map.pieces = { { 0, 1000, 100.0, 0.01, false }, { 1000, 3000, 500.0, 0.02, true } };
    CHECK (std::abs (map.counterAt (500) - 105.0) < 1e-9);
    CHECK (std::abs (map.counterAt (1500) - 510.0) < 1e-9);
    CHECK (map.counterAt (3000) < 0.0);
    CHECK (map.nextStart (0) == 1000);
    CHECK (map.nextStart (1000) == 1000); // none after
}
