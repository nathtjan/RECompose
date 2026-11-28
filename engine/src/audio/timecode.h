// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Timecode and MIDI clock out (protocol 20, M11). The app decides what the time is (RECompose.Core.Timecode: the map from
// plan time to a frame counter, drop-frame labelling aside); this renders it. Everything on the audio thread is stateless
// in the playhead, so a seek, a swap or a repeat is just a new position: LTC is a bi-phase signal written straight into
// the chosen output channel, and MTC quarter-frames and clock ticks go to a lock-free ring that the MIDI thread sends.
#pragma once

#include <array>
#include <atomic>
#include <cstddef>
#include <cstdint>
#include <vector>

namespace rec::audio
{
struct Plan;

enum class TcRate : int
{
    fps24 = 0,
    fps25 = 1,
    fps2997drop = 2,
    fps2997 = 3,
    fps30 = 4
};

int tcNominal (TcRate rate) noexcept;
double tcFps (TcRate rate) noexcept;
bool tcParseRate (const char* name, TcRate& out) noexcept; // "24", "25", "29.97df", "29.97", "30"

struct TcLabel
{
    int h = 0, m = 0, s = 0, f = 0;
};

// The counter (one per frame) as a label; drop-frame skips labels, never frames.
TcLabel tcLabel (std::int64_t counter, TcRate rate) noexcept;

// From plan frame `start` the counter is `counter`, and `perFrame` more per output frame. `locate`: it does not continue the
// previous piece (a jump or a repeat).
struct TcPiece
{
    std::int64_t start = 0;
    std::int64_t end = 0;
    double counter = 0.0;
    double perFrame = 0.0;
    bool locate = false;
};

struct TcMap
{
    TcRate rate = TcRate::fps30;
    std::vector<TcPiece> pieces; // ascending, no overlap

    bool empty() const noexcept { return pieces.empty(); }
    const TcPiece* pieceAt (std::int64_t frame) const noexcept;

    // The counter at a plan frame, or -1 when no piece covers it.
    double counterAt (std::int64_t frame) const noexcept;

    // The first frame after `frame` where a piece starts (the audio thread ends a chunk there), or `frame` when none.
    std::int64_t nextStart (std::int64_t frame) const noexcept;
};

using LtcWord = std::array<std::uint8_t, 80>; // one bit per entry, in transmission order

void ltcWord (TcLabel label, TcRate rate, LtcWord& out) noexcept;

// Adds `frames` mono samples of LTC at `amplitude`: the counter is `counter0` at the first sample and goes up by `perSample`
// (a speed other than 1 stretches the bits, as a tape would).
void renderLtc (double counter0, double perSample, TcRate rate, float amplitude, int frames, float* out) noexcept;

struct TcMidi
{
    std::uint8_t port = 0; // 0 MTC, 1 clock
    std::uint8_t size = 0;
    std::uint8_t bytes[10] {};
};

class TcMidiQueue
{
public:
    void push (const TcMidi& message) noexcept
    {
        const auto w = write_.load (std::memory_order_relaxed);
        const auto next = (w + 1) % kSize;
        if (next == read_.load (std::memory_order_acquire))
            return;
        ring_[w] = message;
        write_.store (next, std::memory_order_release);
    }

    bool pop (TcMidi& out) noexcept
    {
        const auto r = read_.load (std::memory_order_relaxed);
        if (r == write_.load (std::memory_order_acquire))
            return false;
        out = ring_[r];
        read_.store ((r + 1) % kSize, std::memory_order_release);
        return true;
    }

private:
    static constexpr std::size_t kSize = 2048;
    std::array<TcMidi, kSize> ring_ {};
    std::atomic<std::size_t> read_ { 0 }, write_ { 0 };
};

enum class TcWhilePaused : int
{
    stops = 0,
    repeatsLastFrame = 1,
    keepsRunning = 2
};

// What a Player calls as it plays. One player at a time owns the timecode (a transition has two): the one that started playing
// first, until it stops.
class TimecodeOut
{
public:
    // Message thread.
    void setSampleRate (double rate) noexcept { sampleRate_ = rate; }
    void configure (int ltcChannel, float levelDb, bool mtc, bool clock, bool songPosition, TcWhilePaused whilePaused) noexcept;

    // Audio thread. The chunk [position, position + frames) was just played; `out` + `offset` is its first sample.
    void advance (const void* owner, const Plan& plan, std::int64_t position, int frames, float* const* outputs, int numOutputs, int offset) noexcept;

    // Audio thread, from the idle branch of process(): paused (`paused`) or stopped. `position` is where the playhead waits.
    void idle (const void* owner, const Plan* plan, bool paused, std::int64_t position, int frames, float* const* outputs, int numOutputs, int offset = 0) noexcept;

    TcMidiQueue& queue() noexcept { return queue_; }

    // The counter at the playhead as of the last chunk, or -1: for the snapshot.
    double published() const noexcept { return published_.load (std::memory_order_relaxed); }

private:
    void renderLtcInto (float* const* outputs, int numOutputs, int offset, double counter0, double perSample, int frames, TcRate rate) noexcept;
    void sendFullFrame (std::int64_t counter, TcRate rate) noexcept;
    void sendClock (const Plan& plan, std::int64_t position, int frames, bool jumped) noexcept;

    TcMidiQueue queue_;
    std::atomic<int> ltcChannel_ { -1 };
    std::atomic<float> amplitude_ { 0.25f };
    std::atomic<bool> mtc_ { false }, clock_ { false }, songPosition_ { true };
    std::atomic<int> whilePaused_ { 0 };
    std::atomic<double> published_ { -1.0 };
    double sampleRate_ = 48000.0;

    const void* owner_ = nullptr;
    bool running_ = false;
    std::int64_t expected_ = 0;
    double idleCounter_ = 0.0;
    double idlePhase_ = 0.0;
    TcRate idleRate_ = TcRate::fps30;
};
} // namespace rec::audio
