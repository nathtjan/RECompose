// SPDX-License-Identifier: AGPL-3.0-or-later
//
// Small DSP pieces shared by the analysis tool modes.
#pragma once

#include <complex>
#include <cmath>
#include <utility>
#include <vector>

namespace rec::dsp
{
constexpr double pi = 3.14159265358979323846;

/// In-place radix-2 FFT (size a power of two).
inline void fft (std::vector<std::complex<double>>& a)
{
    const size_t n = a.size();
    for (size_t i = 1, j = 0; i < n; ++i)
    {
        size_t bit = n >> 1;
        for (; j & bit; bit >>= 1)
            j ^= bit;
        j ^= bit;
        if (i < j)
            std::swap (a[i], a[j]);
    }

    for (size_t len = 2; len <= n; len <<= 1)
    {
        const double angle = -2 * pi / static_cast<double> (len);
        const std::complex<double> wlen (std::cos (angle), std::sin (angle));
        for (size_t i = 0; i < n; i += len)
        {
            std::complex<double> w (1);
            for (size_t j = 0; j < len / 2; ++j)
            {
                const auto u = a[i + j];
                const auto v = a[i + j + len / 2] * w;
                a[i + j] = u + v;
                a[i + j + len / 2] = u - v;
                w *= wlen;
            }
        }
    }
}

/// A periodic Hann window of the given size.
inline std::vector<double> hann (int size)
{
    std::vector<double> w (static_cast<size_t> (size));
    for (int i = 0; i < size; ++i)
        w[static_cast<size_t> (i)] = 0.5 - 0.5 * std::cos (2 * pi * i / size);
    return w;
}
} // namespace rec::dsp
