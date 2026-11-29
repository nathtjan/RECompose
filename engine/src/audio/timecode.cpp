// SPDX-License-Identifier: AGPL-3.0-or-later
#include "audio/timecode.h"

#include "audio/song.h"

#include <algorithm>
#include <cmath>
#include <cstring>

namespace rec::audio
{
int tcNominal (TcRate rate) noexcept
{
    return rate == TcRate::fps24 ? 24 : rate == TcRate::fps25 ? 25 : 30;
}

double tcFps (TcRate rate) noexcept
{
    return rate == TcRate::fps24 ? 24.0 : rate == TcRate::fps25 ? 25.0 : rate == TcRate::fps30 ? 30.0 : 30000.0 / 1001.0;
}

bool tcParseRate (const char* name, TcRate& out) noexcept
{
    static constexpr std::pair<const char*, TcRate> names[] { { "24", TcRate::fps24 }, { "25", TcRate::fps25 }, { "29.97df", TcRate::fps2997drop },
                                                              { "29.97", TcRate::fps2997 }, { "30", TcRate::fps30 } };
    for (const auto& [text, rate] : names)
        if (std::strcmp (text, name) == 0)
        {
            out = rate;
            return true;
        }
    return false;
}

TcLabel tcLabel (std::int64_t counter, TcRate rate) noexcept
{
    counter = std::max<std::int64_t> (0, counter);
    const auto nominal = tcNominal (rate);
    if (rate == TcRate::fps2997drop)
    {
        // Two labels are skipped at every minute except each tenth: 17982 frames per ten minutes, 1798 in a dropping minute.
        const auto tenMinutes = counter / 17982;
        const auto rest = counter % 17982;
        counter += 18 * tenMinutes + (rest < 2 ? 0 : 2 * ((rest - 2) / 1798));
    }

    TcLabel label;
    label.f = static_cast<int> (counter % nominal);
    const auto seconds = counter / nominal;
    label.s = static_cast<int> (seconds % 60);
    label.m = static_cast<int> (seconds / 60 % 60);
    label.h = static_cast<int> (seconds / 3600 % 24);
    return label;
}

const TcPiece* TcMap::pieceAt (std::int64_t frame) const noexcept
{
    auto it = std::upper_bound (pieces.begin(), pieces.end(), frame, [] (std::int64_t f, const TcPiece& p) { return f < p.start; });
    if (it == pieces.begin())
        return nullptr;
    --it;
    return frame < it->end ? &*it : nullptr;
}

double TcMap::counterAt (std::int64_t frame) const noexcept
{
    const auto* piece = pieceAt (frame);
    return piece == nullptr ? -1.0 : piece->counter + static_cast<double> (frame - piece->start) * piece->perFrame;
}

std::int64_t TcMap::nextStart (std::int64_t frame) const noexcept
{
    auto it = std::upper_bound (pieces.begin(), pieces.end(), frame, [] (std::int64_t f, const TcPiece& p) { return f < p.start; });
    return it == pieces.end() ? frame : it->start;
}

namespace
{
void put (LtcWord& w, int at, int value, int bits) noexcept
{
    for (int i = 0; i < bits; ++i)
        w[static_cast<std::size_t> (at + i)] = static_cast<std::uint8_t> ((value >> i) & 1);
}
} // namespace

void ltcWord (TcLabel label, TcRate rate, LtcWord& w) noexcept
{
    w.fill (0);
    put (w, 0, label.f % 10, 4);
    put (w, 8, label.f / 10, 2);
    w[10] = rate == TcRate::fps2997drop ? 1 : 0;
    put (w, 16, label.s % 10, 4);
    put (w, 24, label.s / 10, 3);
    put (w, 32, label.m % 10, 4);
    put (w, 40, label.m / 10, 3);
    put (w, 48, label.h % 10, 4);
    put (w, 56, label.h / 10, 2);
    // Sync word 0011 1111 1111 1101.
    static constexpr std::uint8_t sync[16] { 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1 };
    std::copy (std::begin (sync), std::end (sync), w.begin() + 64);

    // The polarity correction bit makes the ones even, so every frame starts at the same polarity (bit 27, or 59 at 25 fps).
    int ones = 0;
    for (auto bit : w)
        ones += bit;
    if (ones % 2 != 0)
        w[rate == TcRate::fps25 ? 59 : 27] = 1;
}

void renderLtc (double counter0, double perSample, TcRate rate, float amplitude, int frames, float* out) noexcept
{
    LtcWord word {};
    std::array<int, 81> ones {};
    std::int64_t cached = -1;
    for (int i = 0; i < frames; ++i)
    {
        const double c = counter0 + static_cast<double>(i) * perSample;
        if (c < 0.0)
            continue;
        const auto frame = static_cast<std::int64_t> (std::floor (c));
        if (frame != cached)
        {
            cached = frame;
            ltcWord (tcLabel (frame, rate), rate, word);
            for (int b = 0; b < 80; ++b)
                ones[static_cast<std::size_t> (b + 1)] = ones[static_cast<std::size_t> (b)] + word[static_cast<std::size_t> (b)];
        }

        const double position = (c - static_cast<double> (frame)) * 80.0;
        const int bit = std::min (79, static_cast<int> (position));
        const double inBit = position - bit;
        // A bi-phase mark flips at the start of every bit and in the middle of a one. Each frame starts low.
        int flips = bit + 1 + ones[static_cast<std::size_t> (bit)];
        if (word[static_cast<std::size_t> (bit)] != 0 && inBit >= 0.5)
            ++flips;
        out[i] += (flips % 2 == 1 ? 1.0f : -1.0f) * amplitude;
    }
}

void TimecodeOut::configure (int ltcChannel, float levelDb, bool mtc, bool clock, bool songPosition, TcWhilePaused whilePaused) noexcept
{
    ltcChannel_.store (ltcChannel);
    amplitude_.store (std::pow (10.0f, std::clamp (levelDb, -60.0f, 0.0f) / 20.0f));
    mtc_.store (mtc);
    clock_.store (clock);
    songPosition_.store (songPosition);
    whilePaused_.store (static_cast<int> (whilePaused));
}

void TimecodeOut::renderLtcInto (float* const* outputs, int numOutputs, int offset, double counter0, double perSample, int frames, TcRate rate) noexcept
{
    const int channel = ltcChannel_.load (std::memory_order_relaxed);
    if (channel >= 0 && channel < numOutputs && outputs[channel] != nullptr)
        renderLtc (counter0, perSample, rate, amplitude_.load (std::memory_order_relaxed), frames, outputs[channel] + offset);
}

void TimecodeOut::sendFullFrame (std::int64_t counter, TcRate rate) noexcept
{
    const auto label = tcLabel (counter, rate);
    const int code = rate == TcRate::fps24 ? 0 : rate == TcRate::fps25 ? 1 : rate == TcRate::fps2997drop ? 2 : 3;
    TcMidi m;
    m.port = 0;
    const std::uint8_t bytes[] { 0xF0, 0x7F, 0x7F, 0x01, 0x01, static_cast<std::uint8_t> (label.h | (code << 5)), static_cast<std::uint8_t> (label.m),
                                 static_cast<std::uint8_t> (label.s), static_cast<std::uint8_t> (label.f), 0xF7 };
    std::copy (std::begin (bytes), std::end (bytes), m.bytes);
    m.size = sizeof (bytes);
    queue_.push (m);
}

void TimecodeOut::sendClock (const Plan& plan, std::int64_t position, int frames, bool jumped) noexcept
{
    if (plan.beatFrames <= 0.0)
        return;
    // 24 ticks a beat, on the beats the plan's grid (or tempo map, protocol 22) gives.
    auto ticks = [&plan] (double frame) { return plan.beatPosition (frame) * 24.0; };
    TcMidi m;
    m.port = 1;
    if (jumped)
    {
        if (position <= static_cast<std::int64_t> (plan.gridOrigin) + 1 && position <= 0)
        {
            m.bytes[0] = 0xFA; // start
            m.size = 1;
            queue_.push (m);
        }
        else
        {
            if (songPosition_.load (std::memory_order_relaxed))
            {
                // Song Position Pointer counts sixteenth notes (six ticks) from the start of the song grid.
                const double sixteenths = std::max (0.0, ticks (static_cast<double> (position)) / 6.0);
                const auto p = std::min<std::int64_t> (16383, static_cast<std::int64_t> (sixteenths));
                TcMidi spp;
                spp.port = 1;
                spp.bytes[0] = 0xF2;
                spp.bytes[1] = static_cast<std::uint8_t> (p & 0x7f);
                spp.bytes[2] = static_cast<std::uint8_t> ((p >> 7) & 0x7f);
                spp.size = 3;
                queue_.push (spp);
            }
            m.bytes[0] = 0xFB; // continue
            m.size = 1;
            queue_.push (m);
        }
    }

    const auto first = static_cast<std::int64_t> (std::ceil (ticks (static_cast<double> (position))));
    const auto last = static_cast<std::int64_t> (std::ceil (ticks (static_cast<double> (position + frames))));
    for (auto k = first; k < last; ++k)
    {
        m.bytes[0] = 0xF8;
        m.size = 1;
        queue_.push (m);
    }
}

void TimecodeOut::advance (const void* owner, const Plan& plan, std::int64_t position, int frames, float* const* outputs, int numOutputs, int offset) noexcept
{
    if (owner_ != nullptr && owner_ != owner)
        return;
    owner_ = owner;
    const bool jumped = ! running_ || position != expected_;
    running_ = true;
    expected_ = position + frames;

    const bool clock = clock_.load (std::memory_order_relaxed);
    if (clock)
        sendClock (plan, position, frames, jumped);

    const auto* piece = plan.timecode.pieceAt (position);
    if (piece == nullptr)
    {
        published_.store (-1.0, std::memory_order_relaxed);
        return;
    }

    const auto rate = plan.timecode.rate;
    const double counter0 = piece->counter + static_cast<double> (position - piece->start) * piece->perFrame;
    published_.store (counter0, std::memory_order_relaxed);
    idleRate_ = rate;
    renderLtcInto (outputs, numOutputs, offset, counter0, piece->perFrame, frames, rate);

    if (mtc_.load (std::memory_order_relaxed))
    {
        const bool locate = jumped || (piece->start == position && piece->locate);
        if (locate)
            sendFullFrame (static_cast<std::int64_t> (std::floor (counter0)), rate);
        const double counter1 = counter0 + frames * piece->perFrame;
        const auto first = static_cast<std::int64_t> (std::ceil (counter0 * 4.0 - 1e-9));
        const auto last = static_cast<std::int64_t> (std::ceil (counter1 * 4.0 - 1e-9));
        for (auto k = first; k < last; ++k)
        {
            // Eight quarter-frames carry one label, the one of the even frame the sequence starts on.
            const int n = static_cast<int> (k % 8);
            const auto label = tcLabel (k / 8 * 2, rate);
            const int code = rate == TcRate::fps24 ? 0 : rate == TcRate::fps25 ? 1 : rate == TcRate::fps2997drop ? 2 : 3;
            const int nibbles[8] { label.f & 15, label.f >> 4, label.s & 15, label.s >> 4, label.m & 15, label.m >> 4, label.h & 15, (label.h >> 4) | (code << 1) };
            TcMidi m;
            m.port = 0;
            m.bytes[0] = 0xF1;
            m.bytes[1] = static_cast<std::uint8_t> ((n << 4) | nibbles[n]);
            m.size = 2;
            queue_.push (m);
        }
    }
}

void TimecodeOut::idle (const void* owner, const Plan* plan, bool paused, std::int64_t position, int frames, float* const* outputs, int numOutputs, int offset) noexcept
{
    if (owner_ != owner)
        return;
    if (running_)
    {
        running_ = false;
        if (clock_.load (std::memory_order_relaxed))
        {
            TcMidi m;
            m.port = 1;
            m.bytes[0] = 0xFC; // stop
            m.size = 1;
            queue_.push (m);
        }

        idleCounter_ = plan != nullptr && ! plan->timecode.empty() ? std::max (0.0, plan->timecode.counterAt (position)) : 0.0;
        idlePhase_ = 0.0;
        if (plan != nullptr)
            idleRate_ = plan->timecode.rate;
    }

    const auto mode = static_cast<TcWhilePaused> (whilePaused_.load (std::memory_order_relaxed));
    if (! paused || mode == TcWhilePaused::stops || plan == nullptr || plan->timecode.empty())
    {
        if (! paused)
            owner_ = nullptr; // stopped: the next player to play takes over
        published_.store (paused && plan != nullptr ? plan->timecode.counterAt (position) : -1.0, std::memory_order_relaxed);
        return;
    }

    // Paused: the last frame again (the bits keep their rate), or the counter running on as if playing.
    const double perSample = tcFps (idleRate_) / sampleRate_;
    if (mode == TcWhilePaused::repeatsLastFrame)
    {
        renderLtcInto (outputs, numOutputs, offset, std::floor (idleCounter_) + idlePhase_, perSample, frames, idleRate_);
        idlePhase_ = std::fmod (idlePhase_ + frames * perSample, 1.0);
    }
    else
    {
        renderLtcInto (outputs, numOutputs, offset, idleCounter_, perSample, frames, idleRate_);
        idleCounter_ += frames * perSample;
    }
    published_.store (std::floor (idleCounter_), std::memory_order_relaxed);
}
} // namespace rec::audio
