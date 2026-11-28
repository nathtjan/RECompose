// SPDX-License-Identifier: AGPL-3.0-or-later
#include "audio/encoder.h"

#include <juce_audio_formats/juce_audio_formats.h>
#include <lame.h>

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <vector>

#if JUCE_MAC
 #include <AudioToolbox/AudioToolbox.h>
#elif JUCE_WINDOWS
 #ifndef NOMINMAX
  #define NOMINMAX
 #endif
 #include <windows.h>
 #include <mfapi.h>
 #include <mferror.h>
 #include <mfidl.h>
 #include <mfreadwrite.h>
#endif

namespace rec::audio
{
bool encodeKindFromName (const juce::String& name, EncodeKind& out) noexcept
{
    if (name.isEmpty() || name == "wav")
        out = EncodeKind::wav;
    else if (name == "flac")
        out = EncodeKind::flac;
    else if (name == "mp3")
        out = EncodeKind::mp3;
    else if (name == "aac")
        out = EncodeKind::aac;
    else
        return false;
    return true;
}

bool canEncode (EncodeKind kind) noexcept
{
#if JUCE_MAC || JUCE_WINDOWS
    juce::ignoreUnused (kind);
    return true;
#else
    return kind != EncodeKind::aac;
#endif
}

namespace
{
// WAV and FLAC: JUCE's writers, as protocol 17 had them.
class PcmEncoder final : public FileEncoder
{
public:
    bool open (const juce::File& file, const EncodeSpec& spec, juce::String& error)
    {
        auto stream = std::make_unique<juce::FileOutputStream> (file);
        if (stream->failedToOpen())
        {
            error = "The file could not be written: " + stream->getStatus().getErrorMessage();
            return false;
        }

        const bool flac = spec.kind == EncodeKind::flac;
        juce::WavAudioFormat wav;
        juce::FlacAudioFormat flacFormat;
        juce::AudioFormat& format = flac ? static_cast<juce::AudioFormat&> (flacFormat) : static_cast<juce::AudioFormat&> (wav);
        auto options = juce::AudioFormatWriterOptions{}
                           .withSampleRate (spec.sampleRate)
                           .withNumChannels (spec.channels)
                           .withBitsPerSample (spec.bits == 32 ? 32 : spec.bits == 16 ? 16 : 24);
        if (! flac && spec.bits == 32)
            options = options.withSampleFormat (juce::AudioFormatWriterOptions::SampleFormat::floatingPoint);
        std::unique_ptr<juce::OutputStream> out = std::move (stream);
        writer_ = format.createWriterFor (out, options);
        if (writer_ == nullptr)
        {
            error = "The file format does not allow " + juce::String (spec.channels) + " channels at " + juce::String (spec.bits) + " bits and "
                    + juce::String (spec.sampleRate, 0) + " Hz.";
            return false;
        }
        return true;
    }

    bool write (const float* const* channels, int frames) override { return writer_->writeFromFloatArrays (channels, writer_->getNumChannels(), frames); }

    bool finish() override
    {
        writer_.reset(); // closes and flushes the file
        return true;
    }

private:
    std::unique_ptr<juce::AudioFormatWriter> writer_;
};

// MP3: LAME, constant or variable bitrate, with the LAME tag so players show the right length.
class Mp3Encoder final : public FileEncoder
{
public:
    ~Mp3Encoder() override
    {
        if (lame_ != nullptr)
            lame_close (lame_);
    }

    bool open (const juce::File& file, const EncodeSpec& spec, juce::String& error)
    {
        if (spec.channels < 1 || spec.channels > 2)
        {
            error = "MP3 holds one or two channels; this has " + juce::String (spec.channels) + ".";
            return false;
        }

        channels_ = spec.channels;
        lame_ = lame_init();
        if (lame_ == nullptr)
        {
            error = "The MP3 encoder could not start.";
            return false;
        }

        const int rate = static_cast<int> (spec.sampleRate);
        lame_set_in_samplerate (lame_, rate);
        lame_set_out_samplerate (lame_, rate);
        lame_set_num_channels (lame_, channels_);
        lame_set_mode (lame_, channels_ == 1 ? MONO : JOINT_STEREO);
        lame_set_quality (lame_, 2); // the encoder's own speed against quality: 2 is near the best
        lame_set_bWriteVbrTag (lame_, 1);
        if (spec.vbrQuality >= 0)
        {
            lame_set_VBR (lame_, vbr_default);
            lame_set_VBR_quality (lame_, static_cast<float> (std::clamp (spec.vbrQuality, 0, 9)));
        }
        else
        {
            lame_set_VBR (lame_, vbr_off);
            lame_set_brate (lame_, spec.kbps);
        }

        if (lame_init_params (lame_) < 0 || lame_get_out_samplerate (lame_) != rate)
        {
            error = "MP3 does not allow " + juce::String (spec.kbps) + " kbps at " + juce::String (rate) + " Hz.";
            return false;
        }

        out_ = std::make_unique<juce::FileOutputStream> (file);
        if (out_->failedToOpen())
        {
            error = "The file could not be written: " + out_->getStatus().getErrorMessage();
            return false;
        }
        return true;
    }

    bool write (const float* const* channels, int frames) override
    {
        constexpr int kBlock = 65536;
        buffer_.resize (static_cast<std::size_t> (kBlock + kBlock / 4 + 7200)); // LAME's worst case for a block
        for (int done = 0; done < frames;)
        {
            const int n = std::min (kBlock, frames - done);
            const float* left = channels[0] + done;
            const float* right = channels_ > 1 ? channels[1] + done : left;
            const int bytes = lame_encode_buffer_ieee_float (lame_, left, right, n, buffer_.data(), static_cast<int> (buffer_.size()));
            if (bytes < 0 || ! out_->write (buffer_.data(), static_cast<std::size_t> (bytes)))
                return false;
            done += n;
        }
        return true;
    }

    bool finish() override
    {
        buffer_.resize (std::max<std::size_t> (buffer_.size(), 7200));
        const int bytes = lame_encode_flush (lame_, buffer_.data(), static_cast<int> (buffer_.size()));
        if (bytes < 0 || ! out_->write (buffer_.data(), static_cast<std::size_t> (bytes)))
            return false;

        // The first frame was kept for the LAME tag: the length, and the encoder delay players skip.
        const auto tag = lame_get_lametag_frame (lame_, buffer_.data(), buffer_.size());
        if (tag > 0 && tag <= buffer_.size())
        {
            out_->flush();
            if (out_->setPosition (0))
                out_->write (buffer_.data(), tag);
        }
        out_->flush();
        const bool ok = out_->getStatus().wasOk();
        out_.reset();
        return ok;
    }

private:
    lame_t lame_ = nullptr;
    int channels_ = 2;
    std::unique_ptr<juce::FileOutputStream> out_;
    std::vector<unsigned char> buffer_;
};

#if JUCE_MAC
// AAC in an .m4a: AudioToolbox, the system's own encoder.
class AacEncoder final : public FileEncoder
{
public:
    ~AacEncoder() override
    {
        if (file_ != nullptr)
            ExtAudioFileDispose (file_);
    }

    bool open (const juce::File& file, const EncodeSpec& spec, juce::String& error)
    {
        channels_ = spec.channels;
        const auto path = file.getFullPathName();
        auto* url = CFURLCreateFromFileSystemRepresentation (nullptr, reinterpret_cast<const UInt8*> (path.toRawUTF8()),
                                                             static_cast<CFIndex> (std::strlen (path.toRawUTF8())), false);
        AudioStreamBasicDescription aac {};
        aac.mSampleRate = spec.sampleRate;
        aac.mFormatID = kAudioFormatMPEG4AAC;
        aac.mChannelsPerFrame = static_cast<UInt32> (channels_);
        aac.mFramesPerPacket = 1024;
        const auto created = ExtAudioFileCreateWithURL (url, kAudioFileM4AType, &aac, nullptr, kAudioFileFlags_EraseFile, &file_);
        CFRelease (url);
        if (created != noErr)
        {
            error = "AAC does not allow " + juce::String (channels_) + " channels at " + juce::String (spec.sampleRate, 0) + " Hz.";
            return false;
        }

        AudioStreamBasicDescription pcm {};
        pcm.mSampleRate = spec.sampleRate;
        pcm.mFormatID = kAudioFormatLinearPCM;
        pcm.mFormatFlags = kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked | kAudioFormatFlagIsNonInterleaved;
        pcm.mBitsPerChannel = 32;
        pcm.mChannelsPerFrame = static_cast<UInt32> (channels_);
        pcm.mFramesPerPacket = 1;
        pcm.mBytesPerFrame = 4;
        pcm.mBytesPerPacket = 4;
        if (ExtAudioFileSetProperty (file_, kExtAudioFileProperty_ClientDataFormat, sizeof (pcm), &pcm) != noErr)
        {
            error = "The AAC encoder does not take this audio.";
            return false;
        }

        AudioConverterRef converter = nullptr;
        UInt32 size = sizeof (converter);
        UInt32 bitrate = static_cast<UInt32> (spec.kbps * 1000);
        CFArrayRef config = nullptr;
        if (ExtAudioFileGetProperty (file_, kExtAudioFileProperty_AudioConverter, &size, &converter) != noErr || converter == nullptr
            || AudioConverterSetProperty (converter, kAudioConverterEncodeBitRate, sizeof (bitrate), &bitrate) != noErr
            || ExtAudioFileSetProperty (file_, kExtAudioFileProperty_ConverterConfig, sizeof (config), &config) != noErr)
        {
            error = "AAC does not allow " + juce::String (spec.kbps) + " kbps for " + juce::String (channels_) + " channels at "
                    + juce::String (spec.sampleRate, 0) + " Hz.";
            return false;
        }

        list_.resize (offsetof (AudioBufferList, mBuffers) + sizeof (AudioBuffer) * static_cast<std::size_t> (channels_));
        return true;
    }

    bool write (const float* const* channels, int frames) override
    {
        auto* list = reinterpret_cast<AudioBufferList*> (list_.data());
        list->mNumberBuffers = static_cast<UInt32> (channels_);
        for (int c = 0; c < channels_; ++c)
        {
            list->mBuffers[c].mNumberChannels = 1;
            list->mBuffers[c].mDataByteSize = static_cast<UInt32> (frames) * 4;
            list->mBuffers[c].mData = const_cast<float*> (channels[c]);
        }
        return ExtAudioFileWrite (file_, static_cast<UInt32> (frames), list) == noErr;
    }

    bool finish() override
    {
        const bool ok = ExtAudioFileDispose (file_) == noErr;
        file_ = nullptr;
        return ok;
    }

private:
    ExtAudioFileRef file_ = nullptr;
    int channels_ = 2;
    std::vector<char> list_;
};
#elif JUCE_WINDOWS
// AAC in an .m4a: Media Foundation's encoder, which takes 16-bit PCM at 44.1 or 48 kHz and 96, 128, 160 or 192 kbps.
class AacEncoder final : public FileEncoder
{
public:
    ~AacEncoder() override { close(); }

    bool open (const juce::File& file, const EncodeSpec& spec, juce::String& error)
    {
        channels_ = spec.channels;
        rate_ = spec.sampleRate;
        const auto com = CoInitializeEx (nullptr, COINIT_MULTITHREADED);
        comStarted_ = com == S_OK || com == S_FALSE; // RPC_E_CHANGED_MODE: the thread already has COM, which is enough
        if (FAILED (MFStartup (MF_VERSION, MFSTARTUP_LITE)))
        {
            error = "Media Foundation is not available, so AAC cannot be written.";
            return false;
        }
        mfStarted_ = true;

        file.deleteFile();
        if (FAILED (MFCreateSinkWriterFromURL (file.getFullPathName().toWideCharPointer(), nullptr, nullptr, &writer_)))
        {
            error = "The file could not be written.";
            return false;
        }

        IMFMediaType* out = nullptr;
        IMFMediaType* in = nullptr;
        const auto rate = static_cast<UINT32> (spec.sampleRate);
        const auto ch = static_cast<UINT32> (channels_);
        bool ok = SUCCEEDED (MFCreateMediaType (&out)) && SUCCEEDED (out->SetGUID (MF_MT_MAJOR_TYPE, MFMediaType_Audio))
                  && SUCCEEDED (out->SetGUID (MF_MT_SUBTYPE, MFAudioFormat_AAC)) && SUCCEEDED (out->SetUINT32 (MF_MT_AUDIO_BITS_PER_SAMPLE, 16))
                  && SUCCEEDED (out->SetUINT32 (MF_MT_AUDIO_SAMPLES_PER_SECOND, rate)) && SUCCEEDED (out->SetUINT32 (MF_MT_AUDIO_NUM_CHANNELS, ch))
                  && SUCCEEDED (out->SetUINT32 (MF_MT_AUDIO_AVG_BYTES_PER_SECOND, static_cast<UINT32> (spec.kbps * 1000 / 8)))
                  && SUCCEEDED (writer_->AddStream (out, &stream_));
        ok = ok && SUCCEEDED (MFCreateMediaType (&in)) && SUCCEEDED (in->SetGUID (MF_MT_MAJOR_TYPE, MFMediaType_Audio))
             && SUCCEEDED (in->SetGUID (MF_MT_SUBTYPE, MFAudioFormat_PCM)) && SUCCEEDED (in->SetUINT32 (MF_MT_AUDIO_BITS_PER_SAMPLE, 16))
             && SUCCEEDED (in->SetUINT32 (MF_MT_AUDIO_SAMPLES_PER_SECOND, rate)) && SUCCEEDED (in->SetUINT32 (MF_MT_AUDIO_NUM_CHANNELS, ch))
             && SUCCEEDED (in->SetUINT32 (MF_MT_AUDIO_BLOCK_ALIGNMENT, ch * 2)) && SUCCEEDED (in->SetUINT32 (MF_MT_AUDIO_AVG_BYTES_PER_SECOND, rate * ch * 2))
             && SUCCEEDED (writer_->SetInputMediaType (stream_, in, nullptr)) && SUCCEEDED (writer_->BeginWriting());
        if (out != nullptr)
            out->Release();
        if (in != nullptr)
            in->Release();
        if (! ok)
        {
            error = "AAC does not allow " + juce::String (spec.kbps) + " kbps for " + juce::String (channels_) + " channels at "
                    + juce::String (spec.sampleRate, 0) + " Hz on Windows.";
            return false;
        }
        return true;
    }

    bool write (const float* const* channels, int frames) override
    {
        constexpr int kBlock = 4096;
        for (int done = 0; done < frames;)
        {
            const int n = std::min (kBlock, frames - done);
            const auto bytes = static_cast<DWORD> (n * channels_ * 2);
            IMFMediaBuffer* buffer = nullptr;
            IMFSample* sample = nullptr;
            BYTE* data = nullptr;
            bool ok = SUCCEEDED (MFCreateMemoryBuffer (bytes, &buffer)) && SUCCEEDED (buffer->Lock (&data, nullptr, nullptr));
            if (ok)
            {
                auto* pcm = reinterpret_cast<int16_t*> (data);
                for (int i = 0; i < n; ++i)
                    for (int c = 0; c < channels_; ++c)
                        pcm[i * channels_ + c] = static_cast<int16_t> (std::lround (std::clamp (channels[c][done + i], -1.0f, 1.0f) * 32767.0f));
                buffer->Unlock();
                const auto start = static_cast<LONGLONG> (static_cast<double> (written_) * 1.0e7 / rate_);
                const auto end = static_cast<LONGLONG> (static_cast<double> (written_ + n) * 1.0e7 / rate_);
                ok = SUCCEEDED (buffer->SetCurrentLength (bytes)) && SUCCEEDED (MFCreateSample (&sample)) && SUCCEEDED (sample->AddBuffer (buffer))
                     && SUCCEEDED (sample->SetSampleTime (start)) && SUCCEEDED (sample->SetSampleDuration (end - start))
                     && SUCCEEDED (writer_->WriteSample (stream_, sample));
            }
            if (sample != nullptr)
                sample->Release();
            if (buffer != nullptr)
                buffer->Release();
            if (! ok)
                return false;
            written_ += n;
            done += n;
        }
        return true;
    }

    bool finish() override
    {
        const bool ok = writer_ != nullptr && SUCCEEDED (writer_->Finalize());
        close();
        return ok;
    }

private:
    void close()
    {
        if (writer_ != nullptr)
        {
            writer_->Release();
            writer_ = nullptr;
        }
        if (mfStarted_)
            MFShutdown();
        if (comStarted_)
            CoUninitialize();
        mfStarted_ = comStarted_ = false;
    }

    IMFSinkWriter* writer_ = nullptr;
    DWORD stream_ = 0;
    int channels_ = 2;
    double rate_ = 48000.0;
    std::int64_t written_ = 0;
    bool comStarted_ = false, mfStarted_ = false;
};
#endif

template <typename Encoder>
std::unique_ptr<FileEncoder> make (const juce::File& file, const EncodeSpec& spec, juce::String& error)
{
    auto encoder = std::make_unique<Encoder>();
    if (! encoder->open (file, spec, error))
        return nullptr;
    return encoder;
}
} // namespace

std::unique_ptr<FileEncoder> FileEncoder::open (const juce::File& file, const EncodeSpec& spec, juce::String& error)
{
    file.deleteFile();
    switch (spec.kind)
    {
        case EncodeKind::wav:
        case EncodeKind::flac:
            return make<PcmEncoder> (file, spec, error);
        case EncodeKind::mp3:
            return make<Mp3Encoder> (file, spec, error);
        case EncodeKind::aac:
#if JUCE_MAC || JUCE_WINDOWS
            if (spec.channels < 1 || spec.channels > 2)
            {
                error = "AAC here holds one or two channels; this has " + juce::String (spec.channels) + ".";
                return nullptr;
            }
            return make<AacEncoder> (file, spec, error);
#else
            error = "AAC needs the system's encoder, which this system does not have.";
            return nullptr;
#endif
    }
    error = "Unknown format.";
    return nullptr;
}
} // namespace rec::audio
