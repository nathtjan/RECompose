// SPDX-License-Identifier: AGPL-3.0-or-later
#include "audio_features.h"

#include "dsp.h"
#include "message_handler.h"

#include <juce_audio_formats/juce_audio_formats.h>

#include <CDSPResampler.h>

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <memory>

namespace rec::features
{
namespace
{
    using dsp::pi;

    void print (const juce::var& value) { std::printf ("%s\n", toJson (value).c_str()); }

    int fail (const juce::String& problem, int code)
    {
        auto* o = new juce::DynamicObject();
        juce::var answer (o);
        o->setProperty ("ok", false);
        o->setProperty ("problem", problem);
        print (answer);
        return code;
    }

    std::vector<float> resample (const std::vector<float>& x, double from, double to)
    {
        if (std::abs (from - to) < 0.5 || x.empty())
            return x;
        const int inLength = static_cast<int> (x.size());
        const int outLength = static_cast<int> (std::llround (inLength * to / from));
        std::vector<double> in (x.begin(), x.end());
        std::vector<double> out (static_cast<size_t> (outLength));
        r8b::CDSPResampler24 resampler (from, to, 65536);
        resampler.oneshot (in.data(), inLength, out.data(), outLength);
        std::vector<float> result (out.size());
        std::transform (out.begin(), out.end(), result.begin(), [] (double v) { return static_cast<float> (v); });
        return result;
    }

    /// Adds one file into the mix: a mono file goes to every channel, a wider one channel c to c % width.
    bool addFile (const char* path, double gain, int width, double& rate, std::vector<std::vector<float>>& mix, juce::String& problem)
    {
        juce::AudioFormatManager formats;
        formats.registerBasicFormats();
        const juce::File file (juce::String::fromUTF8 (path));
        std::unique_ptr<juce::AudioFormatReader> reader (file.existsAsFile() ? formats.createReaderFor (file) : nullptr);
        if (reader == nullptr)
        {
            problem = (file.existsAsFile() ? "Can't read " : "File missing: ") + file.getFileName();
            return false;
        }

        const auto total = reader->lengthInSamples;
        if (total <= 0 || total > std::int64_t (1) << 31)
        {
            problem = file.getFileName() + (total <= 0 ? " is empty" : " is too long to analyse");
            return false;
        }

        const int channels = juce::jmax (1, static_cast<int> (reader->numChannels));
        std::vector<std::vector<float>> own (static_cast<size_t> (width), std::vector<float> (static_cast<size_t> (total), 0.0f));
        juce::AudioBuffer<float> buffer (channels, 65536);
        for (juce::int64 start = 0; start < total; start += buffer.getNumSamples())
        {
            const int n = static_cast<int> (juce::jmin<juce::int64> (buffer.getNumSamples(), total - start));
            reader->read (buffer.getArrayOfWritePointers(), channels, start, n);
            for (int c = 0; c < channels; ++c)
            {
                // Mono to one channel: the average; to more: a mono file plays on each.
                const float g = static_cast<float> (width == 1 ? gain / channels : gain);
                for (int target = 0; target < width; ++target)
                {
                    if (width > 1 && channels > 1 && c % width != target)
                        continue;
                    const float* src = buffer.getReadPointer (c);
                    float* dst = own[static_cast<size_t> (target)].data() + start;
                    for (int i = 0; i < n; ++i)
                        dst[i] += src[i] * g;
                }
            }
        }

        if (rate <= 0)
            rate = reader->sampleRate;
        for (int c = 0; c < width; ++c)
        {
            auto ch = resample (own[static_cast<size_t> (c)], reader->sampleRate, rate);
            auto& out = mix[static_cast<size_t> (c)];
            if (out.size() < ch.size())
                out.resize (ch.size(), 0.0f);
            for (size_t i = 0; i < ch.size(); ++i)
                out[i] += ch[i];
        }
        return true;
    }

    /// The files in argv[2..] mixed to `width` channels at `rate` (0 = the first file's rate).
    bool readMix (int argc, char* argv[], int width, double& rate, std::vector<std::vector<float>>& mix, juce::String& problem)
    {
        mix.assign (static_cast<size_t> (width), {});
        double gain = 1;
        int files = 0;
        for (int i = 2; i < argc; ++i)
        {
            if (std::strcmp (argv[i], "--gain") == 0 && i + 1 < argc)
            {
                gain = std::pow (10.0, std::atof (argv[++i]) / 20);
                continue;
            }
            if (! addFile (argv[i], gain, width, rate, mix, problem))
                return false;
            gain = 1;
            ++files;
        }
        if (files == 0)
            problem = "No files given";
        return files > 0;
    }

    juce::var rounded (double v, double scale) { return juce::var (std::round (v * scale) / scale); }

    struct Biquad
    {
        double b0, b1, b2, a1, a2;
        double z1 = 0, z2 = 0;

        double process (double x)
        {
            const double y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return y;
        }
    };

    /// The two BS.1770 K-weighting stages for any sample rate (the 48 kHz coefficients, re-derived).
    std::pair<Biquad, Biquad> kWeighting (double rate)
    {
        double f0 = 1681.974450955533, gain = 3.999843853973347, q = 0.7071752369554196;
        double k = std::tan (pi * f0 / rate);
        const double vh = std::pow (10.0, gain / 20), vb = std::pow (vh, 0.4996667741545416);
        double a0 = 1 + k / q + k * k;
        Biquad shelf { (vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0,
                       2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0 };

        f0 = 38.13547087602444;
        q = 0.5003270373238773;
        k = std::tan (pi * f0 / rate);
        a0 = 1 + k / q + k * k;
        Biquad highPass { 1, -2, 1, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0 };
        return { shelf, highPass };
    }
} // namespace

std::vector<std::array<float, 12>> chromagram (const float* x, int count, double rate, double hopSec)
{
    constexpr int size = 8192;
    std::vector<std::array<float, 12>> frames;
    if (count <= 0 || rate <= 0)
        return frames;

    // Which pitch class each FFT bin from 55 Hz to 2 kHz belongs to.
    std::vector<int> pitchClass (size / 2, -1);
    for (int k = 1; k < size / 2; ++k)
    {
        const double f = k * rate / size;
        if (f >= 55 && f <= 2000)
            pitchClass[static_cast<size_t> (k)] = ((static_cast<int> (std::lround (69 + 12 * std::log2 (f / 440))) % 12) + 12) % 12;
    }

    const auto window = dsp::hann (size);
    std::vector<std::complex<double>> bins (size);
    float loudest = 0;
    const int hop = std::max (1, static_cast<int> (std::lround (hopSec * rate)));
    for (int start = 0; start < count; start += hop)
    {
        // Frames are centred on their time.
        const int from = start - size / 2;
        for (int i = 0; i < size; ++i)
        {
            const int j = from + i;
            bins[static_cast<size_t> (i)] = j >= 0 && j < count ? x[j] * window[static_cast<size_t> (i)] : 0.0;
        }
        dsp::fft (bins);

        std::array<float, 12> chroma {};
        for (int k = 1; k < size / 2; ++k)
        {
            if (const int pc = pitchClass[static_cast<size_t> (k)]; pc >= 0)
                chroma[static_cast<size_t> (pc)] += static_cast<float> (std::norm (bins[static_cast<size_t> (k)]));
        }
        for (const float v : chroma)
            loudest = std::max (loudest, v);
        frames.push_back (chroma);
    }

    if (loudest > 0)
        for (auto& f : frames)
            for (auto& v : f)
                v /= loudest;
    return frames;
}

Envelope onsetEnvelope (const float* x, int count, double rate)
{
    constexpr int size = 1024;
    Envelope env;
    if (count <= 0 || rate <= 0)
        return env;

    const auto window = dsp::hann (size);
    const int lowBins = std::max (2, static_cast<int> (150.0 * size / rate));
    std::vector<std::complex<double>> bins (size);
    std::vector<double> previous (size / 2, 0.0), current (size / 2);
    const auto frames = static_cast<int> (static_cast<double> (count) / rate * 100);
    for (int f = 0; f < frames; ++f)
    {
        const auto from = static_cast<int> (std::llround (f * rate / 100)) - size / 2;
        for (int i = 0; i < size; ++i)
        {
            const int j = from + i;
            bins[static_cast<size_t> (i)] = j >= 0 && j < count ? x[j] * window[static_cast<size_t> (i)] : 0.0;
        }
        dsp::fft (bins);

        double flux = 0, low = 0;
        for (int k = 1; k < size / 2; ++k)
        {
            current[static_cast<size_t> (k)] = std::log1p (100 * std::abs (bins[static_cast<size_t> (k)]));
            const double rise = std::max (0.0, current[static_cast<size_t> (k)] - previous[static_cast<size_t> (k)]);
            flux += rise;
            if (k < lowBins)
                low += rise;
        }
        std::swap (previous, current);
        env.flux.push_back (static_cast<float> (flux));
        env.low.push_back (static_cast<float> (low));
    }
    return env;
}

Loudness measureLoudness (const std::vector<std::vector<float>>& channels, double rate)
{
    Loudness result;
    if (channels.empty() || channels[0].empty() || rate <= 0)
        return result;

    const auto length = channels[0].size();
    const auto step = static_cast<size_t> (std::lround (rate * 0.1)); // 400 ms blocks, 75 % overlap
    const size_t steps = length / step;

    // The K-weighted energy of each 100 ms step, summed over the channels.
    std::vector<double> energy (steps, 0.0);
    for (const auto& channel : channels)
    {
        auto [shelf, highPass] = kWeighting (rate);
        for (size_t s = 0; s < steps; ++s)
        {
            double sum = 0;
            for (size_t i = s * step; i < (s + 1) * step; ++i)
            {
                const double y = highPass.process (shelf.process (channel[i]));
                sum += y * y;
            }
            energy[s] += sum;
        }
    }

    std::vector<double> blocks; // mean square per block
    for (size_t s = 0; s + 4 <= steps; ++s)
        blocks.push_back ((energy[s] + energy[s + 1] + energy[s + 2] + energy[s + 3]) / static_cast<double> (4 * step));

    auto lufs = [] (double power) { return -0.691 + 10 * std::log10 (std::max (power, 1e-20)); };
    auto gatedMean = [&] (double gate, double& mean)
    {
        double sum = 0;
        int n = 0;
        for (const double b : blocks)
            if (lufs (b) > gate)
            {
                sum += b;
                ++n;
            }
        mean = n > 0 ? sum / n : 0;
        return n;
    };

    double mean = 0;
    if (gatedMean (-70, mean) > 0)
    {
        const double relative = lufs (mean) - 10;
        if (gatedMean (relative, mean) > 0)
            result.integratedLufs = lufs (mean);
    }

    // True peak: 4x oversampled, in chunks.
    double peak = 0;
    for (const auto& channel : channels)
    {
        constexpr int chunk = 16384;
        r8b::CDSPResampler24 up (rate, rate * 4, chunk);
        std::vector<double> in (chunk);
        for (size_t start = 0; start < length + chunk; start += chunk) // the extra chunk of zeros flushes the filter
        {
            for (int i = 0; i < chunk; ++i)
                in[static_cast<size_t> (i)] = start + static_cast<size_t> (i) < length ? channel[start + static_cast<size_t> (i)] : 0.0;
            double* out = nullptr;
            const int n = up.process (in.data(), chunk, out);
            for (int i = 0; i < n; ++i)
                peak = std::max (peak, std::abs (out[i]));
        }
    }
    result.truePeakDb = 20 * std::log10 (std::max (peak, 1e-6));
    return result;
}

Pitch pitchTrack (const float* x, int count, double rate)
{
    Pitch result;
    if (count <= 0 || rate <= 0)
        return result;

    const int window = static_cast<int> (std::lround (0.046 * rate)); // three periods of 70 Hz
    const int minLag = static_cast<int> (rate / 1000), maxLag = std::min (window - 1, static_cast<int> (rate / 70));
    const int hop = static_cast<int> (std::lround (0.02 * rate));
    std::vector<double> d (static_cast<size_t> (maxLag + 2));
    const double quiet = std::pow (10.0, -45.0 / 20);

    for (int start = 0; start + window + maxLag < count; start += hop)
    {
        double energy = 0;
        for (int i = 0; i < window; i++)
            energy += static_cast<double> (x[start + i]) * x[start + i];
        if (std::sqrt (energy / window) < quiet)
        {
            result.f0.push_back (0);
            result.confidence.push_back (0);
            continue;
        }

        // The difference function and its cumulative mean normalised form (YIN steps 2 and 3).
        double running = 0;
        int lag = -1;
        d[0] = 1;
        for (int tau = 1; tau <= maxLag; tau++)
        {
            double sum = 0;
            for (int i = 0; i < window; i++)
            {
                const double diff = x[start + i] - x[start + i + tau];
                sum += diff * diff;
            }
            running += sum;
            d[static_cast<size_t> (tau)] = running > 0 ? sum * tau / running : 1;
        }
        // The first dip under the threshold, followed to its bottom (step 4).
        for (int tau = minLag; tau <= maxLag; tau++)
        {
            if (d[static_cast<size_t> (tau)] < 0.15)
            {
                while (tau + 1 <= maxLag && d[static_cast<size_t> (tau + 1)] < d[static_cast<size_t> (tau)])
                    ++tau;
                lag = tau;
                break;
            }
        }
        if (lag < 0)
        {
            result.f0.push_back (0);
            result.confidence.push_back (0);
            continue;
        }

        // Between the lags (step 5).
        double exact = lag;
        if (lag > minLag && lag < maxLag)
        {
            const double a = d[static_cast<size_t> (lag - 1)], b = d[static_cast<size_t> (lag)], c = d[static_cast<size_t> (lag + 1)];
            const double denominator = a - 2 * b + c;
            if (std::abs (denominator) > 1e-12)
                exact += 0.5 * (a - c) / denominator;
        }
        result.f0.push_back (static_cast<float> (rate / exact));
        result.confidence.push_back (static_cast<float> (std::clamp (1 - d[static_cast<size_t> (lag)], 0.0, 1.0)));
    }
    return result;
}

int run (const char* mode, int argc, char* argv[])
{
    const bool loud = std::strcmp (mode, "loudness") == 0;
    const bool pitch = std::strcmp (mode, "pitch") == 0;
    std::vector<std::vector<float>> mix;
    double rate = loud ? 0 : pitch ? 11025 : 22050;
    juce::String problem;
    if (! readMix (argc, argv, loud ? 2 : 1, rate, mix, problem))
        return fail (problem, 2);

    auto* o = new juce::DynamicObject();
    juce::var answer (o);
    o->setProperty ("ok", true);
    o->setProperty ("durationSec", rounded (static_cast<double> (mix[0].size()) / rate, 1000));
    const auto count = static_cast<int> (mix[0].size());

    if (loud)
    {
        const auto l = measureLoudness (mix, rate);
        o->setProperty ("integratedLufs", rounded (l.integratedLufs, 100));
        o->setProperty ("truePeakDb", rounded (l.truePeakDb, 100));
    }
    else if (pitch)
    {
        const auto track = pitchTrack (mix[0].data(), count, rate);
        o->setProperty ("rate", 50);
        juce::Array<juce::var> f0, confidence;
        for (size_t i = 0; i < track.f0.size(); ++i)
        {
            f0.add (rounded (track.f0[i], 10));
            confidence.add (rounded (track.confidence[i], 100));
        }
        o->setProperty ("f0", f0);
        o->setProperty ("confidence", confidence);
    }
    else if (std::strcmp (mode, "chroma") == 0)
    {
        o->setProperty ("hopSec", 0.1);
        juce::Array<juce::var> rows;
        for (const auto& frame : chromagram (mix[0].data(), count, rate))
        {
            juce::Array<juce::var> row;
            for (const float v : frame)
                row.add (rounded (v, 10000));
            rows.add (row);
        }
        o->setProperty ("chroma", rows);
    }
    else
    {
        const auto env = onsetEnvelope (mix[0].data(), count, rate);
        o->setProperty ("rate", 100);
        juce::Array<juce::var> flux, low;
        for (size_t i = 0; i < env.flux.size(); ++i)
        {
            flux.add (rounded (env.flux[i], 100));
            low.add (rounded (env.low[i], 100));
        }
        o->setProperty ("flux", flux);
        o->setProperty ("low", low);
    }

    print (answer);
    return 0;
}
} // namespace rec::features
