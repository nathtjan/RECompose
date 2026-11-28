/* SPDX-License-Identifier: AGPL-3.0-or-later */
/* LAME's build is autotools; this is the little its encoder library needs, for every platform the engine builds on. */
#ifndef RECOMPOSE_LAME_CONFIG_H
#define RECOMPOSE_LAME_CONFIG_H

#define STDC_HEADERS 1
#define HAVE_ERRNO_H 1
#define HAVE_FCNTL_H 1
#define HAVE_LIMITS_H 1
#define HAVE_STDINT_H 1
#define HAVE_STRCHR 1
#define HAVE_MEMCPY 1
#define PROTOTYPES 1
#define USE_FAST_LOG 1
#define PACKAGE "lame"
#define VERSION "3.100"

#include <stdint.h>

typedef float ieee754_float32_t;

#endif
