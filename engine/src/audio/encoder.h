// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Files that Render audio writes (protocol 17, formats in protocol 21): WAV and FLAC through JUCE, MP3 through LAME,
// AAC (.m4a) through the system's encoder (AudioToolbox on macOS, Media Foundation on Windows; none on Linux).
// Message thread only: nothing here runs on the audio thread.
#pragma once

#include <juce_core/juce_core.h>

#include <memory>

namespace rec::audio
{
enum class EncodeKind
{
    wav,
    flac,
    mp3,
    aac
};

struct EncodeSpec
{
    EncodeKind kind = EncodeKind::wav;
    int bits = 24;       // WAV (16, 24, 32 float) and FLAC (16, 24)
    int kbps = 256;      // MP3 at a constant bitrate, AAC
    int vbrQuality = -1; // MP3: 0 (best) to 9 for a variable bitrate; -1 is constant
    double sampleRate = 48000.0;
    int channels = 2;
};

bool encodeKindFromName (const juce::String& name, EncodeKind& out) noexcept;

// False where this build or system has no encoder for it (AAC on Linux).
bool canEncode (EncodeKind kind) noexcept;

class FileEncoder
{
public:
    virtual ~FileEncoder() = default;

    // `channels` holds spec.channels pointers of `frames` samples each, -1 to 1.
    virtual bool write (const float* const* channels, int frames) = 0;

    // Flushes and closes the file; false when it could not be completed.
    virtual bool finish() = 0;

    // The file is replaced. Null with `error` set when the format, rate, channels or bitrate cannot be written.
    static std::unique_ptr<FileEncoder> open (const juce::File& file, const EncodeSpec& spec, juce::String& error);
};
} // namespace rec::audio
