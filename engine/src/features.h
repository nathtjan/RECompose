// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Smart analysis tool modes (milestone 12), short-lived low-priority processes like onsets.
// The files given are mixed: mono at 22.05 kHz for chroma and envelope, stereo at the first
// file's rate for loudness. `--gain dB` before a file sets its level in the mix.
//
//   recompose-engine chroma [--gain dB] <file> ...
//       {"ok":true,"durationSec":..,"hopSec":0.1,"chroma":[[c, c#, ... b] x 12, ...]}
//       Energy per pitch class (C first) in 0.1 s frames, scaled so the loudest bin is 1.
//
//   recompose-engine envelope [--gain dB] <file> ...
//       {"ok":true,"durationSec":..,"rate":100,"flux":[..],"low":[..]}
//       Onset strength at 100 Hz: spectral flux of the whole band and below 150 Hz (kick and bass).
//
//   recompose-engine loudness [--gain dB] <file> ...
//       {"ok":true,"durationSec":..,"integratedLufs":..,"truePeakDb":..}
//       EBU R128 integrated loudness and the true peak (4x oversampled) of the mix.
//
//   recompose-engine pitch [--gain dB] <file> ...
//       {"ok":true,"durationSec":..,"rate":50,"f0":[hz, ...],"confidence":[0..1, ...]}
//       The pitch of a lead vocal (YIN) every 20 ms, 0 where it is unvoiced or quiet.
//
// On failure each prints {"ok":false,"problem":"..."} and exits with a non-zero code.
#pragma once

#include <array>
#include <vector>

namespace rec::features
{
/// Energy per pitch class (C = 0) of each hopSec frame, scaled so the loudest value is 1.
std::vector<std::array<float, 12>> chromagram (const float* mono, int count, double rate, double hopSec = 0.1);

struct Envelope
{
    std::vector<float> flux; // the whole band
    std::vector<float> low;  // below 150 Hz
};

/// Onset strength at 100 frames per second.
Envelope onsetEnvelope (const float* mono, int count, double rate);

struct Loudness
{
    double integratedLufs = -70; // -70 or below: silence
    double truePeakDb = -120;
};

/// BS.1770-4 integrated loudness (gated) and true peak of the channels, all the same length.
Loudness measureLoudness (const std::vector<std::vector<float>>& channels, double rate);

struct Pitch
{
    std::vector<float> f0;         // Hz, 0 = none
    std::vector<float> confidence; // 0..1
};

/// YIN pitch from 70 Hz to 1 kHz every 20 ms; frames under −45 dBFS are unvoiced.
Pitch pitchTrack (const float* mono, int count, double rate);

int run (const char* mode, int argc, char* argv[]);
} // namespace rec::features
