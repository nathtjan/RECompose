// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Render audio's files (protocol 21): MP3 through LAME read back with JUCE's decoder, the channel limits, and AAC where
// the system has an encoder.
#include "check.h"

#include "audio/encoder.h"

#include <juce_audio_formats/juce_audio_formats.h>

#include <algorithm>
#include <cmath>
#include <cstring>
#include <vector>

using namespace rec::audio;

namespace
{
juce::File temp (const char* name)
{
    return juce::File::getSpecialLocation (juce::File::tempDirectory).getChildFile (juce::String ("recompose-encoder-") + name);
}

// Two seconds of a 1 kHz sine at half level, in pieces as the engine writes them.
bool writeSine (FileEncoder& encoder, double rate, int channels, double seconds = 2.0)
{
    const int total = static_cast<int> (rate * seconds);
    std::vector<std::vector<float>> data (static_cast<std::size_t> (channels), std::vector<float> (static_cast<std::size_t> (total)));
    for (auto& channel : data)
        for (int i = 0; i < total; ++i)
            channel[static_cast<std::size_t> (i)] = 0.5f * static_cast<float> (std::sin (2.0 * 3.14159265358979 * 1000.0 * i / rate));

    for (int done = 0; done < total;)
    {
        const int n = std::min (30000, total - done);
        std::vector<const float*> pointers;
        for (auto& channel : data)
            pointers.push_back (channel.data() + done);
        if (! encoder.write (pointers.data(), n))
            return false;
        done += n;
    }
    return encoder.finish();
}

struct ReadBack
{
    double rate = 0;
    int channels = 0;
    std::int64_t frames = 0;
    float peak = 0;
};

ReadBack readMp3 (const juce::File& file)
{
    juce::MP3AudioFormat mp3;
    ReadBack r;
    std::unique_ptr<juce::AudioFormatReader> reader (mp3.createReaderFor (file.createInputStream().release(), true));
    if (reader == nullptr)
        return r;
    r.rate = reader->sampleRate;
    r.channels = static_cast<int> (reader->numChannels);
    r.frames = reader->lengthInSamples;
    juce::AudioBuffer<float> buffer (r.channels, static_cast<int> (r.frames));
    reader->read (&buffer, 0, static_cast<int> (r.frames), 0, true, true);
    for (int c = 0; c < r.channels; ++c)
        r.peak = std::max (r.peak, buffer.getMagnitude (c, 0, static_cast<int> (r.frames)));
    return r;
}
} // namespace

TEST ("encoder: an MP3 at a constant bitrate reads back at its rate, length and level")
{
    const auto file = temp ("cbr.mp3");
    EncodeSpec spec;
    spec.kind = EncodeKind::mp3;
    spec.kbps = 192;
    spec.sampleRate = 44100;
    juce::String error;
    auto encoder = FileEncoder::open (file, spec, error);
    CHECK (encoder != nullptr);
    if (encoder == nullptr)
        return;
    CHECK (writeSine (*encoder, 44100, 2));

    const auto back = readMp3 (file);
    CHECK (std::abs (back.rate - 44100) < 0.5);
    CHECK (back.channels == 2);
    CHECK (std::abs (back.frames - 2 * 44100) < 4000); // the decoder may keep the encoder's delay and padding
    CHECK (back.peak > 0.4f && back.peak < 0.6f);
    const auto bytes = file.getSize();
    CHECK (bytes > 192000 / 8 * 2 * 8 / 10 && bytes < 192000 / 8 * 2 * 12 / 10); // 192 kbps for two seconds
    file.deleteFile();
}

TEST ("encoder: a variable-bitrate MP3 in mono, and MP3 refuses more than two channels")
{
    const auto file = temp ("vbr.mp3");
    EncodeSpec spec;
    spec.kind = EncodeKind::mp3;
    spec.vbrQuality = 2;
    spec.sampleRate = 48000;
    spec.channels = 1;
    juce::String error;
    auto encoder = FileEncoder::open (file, spec, error);
    CHECK (encoder != nullptr);
    if (encoder != nullptr)
    {
        CHECK (writeSine (*encoder, 48000, 1));
        const auto back = readMp3 (file);
        CHECK (back.channels == 1);
        CHECK (std::abs (back.rate - 48000) < 0.5);
        CHECK (back.peak > 0.4f && back.peak < 0.6f);
    }

    spec.channels = 6;
    CHECK (FileEncoder::open (file, spec, error) == nullptr);
    CHECK (error.contains ("two channels"));
    file.deleteFile();
}

TEST ("encoder: AAC is written into an MPEG-4 file where the system has an encoder, and refused where not")
{
    const auto file = temp ("aac.m4a");
    EncodeSpec spec;
    spec.kind = EncodeKind::aac;
    spec.kbps = 192;
    spec.sampleRate = 48000;
    juce::String error;
    auto encoder = FileEncoder::open (file, spec, error);
    if (! canEncode (EncodeKind::aac))
    {
        CHECK (encoder == nullptr);
        CHECK (error.isNotEmpty());
        return;
    }

    CHECK (encoder != nullptr);
    if (encoder == nullptr)
    {
        std::printf ("  AAC: %s\n", error.toRawUTF8());
        return;
    }
    CHECK (writeSine (*encoder, 48000, 2));
    juce::MemoryBlock head;
    file.loadFileAsData (head);
    CHECK (head.getSize() > 8 && std::memcmp (static_cast<const char*> (head.getData()) + 4, "ftyp", 4) == 0);
    CHECK (file.getSize() > 192000 / 8 * 2 * 5 / 10); // about 48 kB for two seconds at 192 kbps
    file.deleteFile();
}

TEST ("encoder: WAV and FLAC are written as before")
{
    for (auto kind : { EncodeKind::wav, EncodeKind::flac })
    {
        const auto file = temp (kind == EncodeKind::wav ? "pcm.wav" : "pcm.flac");
        EncodeSpec spec;
        spec.kind = kind;
        spec.bits = 16;
        spec.sampleRate = 44100;
        juce::String error;
        auto encoder = FileEncoder::open (file, spec, error);
        CHECK (encoder != nullptr);
        if (encoder == nullptr)
            continue;
        CHECK (writeSine (*encoder, 44100, 2, 0.5));
        juce::AudioFormatManager formats;
        formats.registerBasicFormats();
        std::unique_ptr<juce::AudioFormatReader> reader (formats.createReaderFor (file));
        CHECK (reader != nullptr && reader->lengthInSamples == 22050 && reader->bitsPerSample == 16);
        reader.reset();
        file.deleteFile();
    }
}
