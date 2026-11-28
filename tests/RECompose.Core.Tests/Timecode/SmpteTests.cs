// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Timecode;

namespace RECompose.Core.Tests.Timecode;

public class SmpteTests
{
    [Theory]
    [InlineData(TimecodeRate.Fps30, "01:00:00:00", 108000)]
    [InlineData(TimecodeRate.Fps25, "01:00:00:00", 90000)]
    [InlineData(TimecodeRate.Fps24, "00:00:01:00", 24)]
    [InlineData(TimecodeRate.Fps2997, "01:00:00:00", 108000)]
    [InlineData(TimecodeRate.Fps2997Drop, "01:00:00;00", 107892)]
    [InlineData(TimecodeRate.Fps2997Drop, "00:10:00;00", 17982)]
    [InlineData(TimecodeRate.Fps2997Drop, "00:01:00;02", 1800)]
    [InlineData(TimecodeRate.Fps2997Drop, "00:00:59;29", 1799)]
    public void A_label_and_its_frame_count_round_trip(TimecodeRate rate, string label, long frames)
    {
        Assert.Equal(frames, Smpte.Parse(label, rate));
        Assert.Equal(label, Smpte.Format(frames, rate));
    }

    [Fact]
    public void Drop_frame_skips_two_labels_each_minute_but_not_each_tenth_and_stays_in_step_with_the_counter()
    {
        Assert.Equal("00:01:00;02", Smpte.Format(1800, TimecodeRate.Fps2997Drop));
        Assert.Equal("00:10:00;00", Smpte.Format(17982, TimecodeRate.Fps2997Drop));
        Assert.Equal("00:09:59;29", Smpte.Format(17981, TimecodeRate.Fps2997Drop));
        for (long f = 0; f < 200_000; f += 997)
            Assert.Equal(f, Smpte.Parse(Smpte.Format(f, TimecodeRate.Fps2997Drop), TimecodeRate.Fps2997Drop));
    }

    [Theory]
    [InlineData("00:01:00;00", TimecodeRate.Fps2997Drop)] // dropped
    [InlineData("00:00:00:30", TimecodeRate.Fps30)]
    [InlineData("00:00:00:25", TimecodeRate.Fps25)]
    [InlineData("00:60:00:00", TimecodeRate.Fps30)]
    [InlineData("1:2:3", TimecodeRate.Fps30)]
    [InlineData("aa:00:00:00", TimecodeRate.Fps30)]
    [InlineData(null, TimecodeRate.Fps30)]
    public void A_label_that_does_not_exist_is_refused(string? label, TimecodeRate rate) => Assert.Null(Smpte.Parse(label, rate));
}
