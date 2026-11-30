// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Arrangements;
using RECompose.Core.Planning;

namespace RECompose.Core.Tests.Arrangements;

public class QuickOrderLimitTests
{
    [Theory]
    [InlineData("C x99999999999")]
    [InlineData("C +99999999999")]
    [InlineData("C -99999999999")]
    [InlineData("C (1-99999999999)")]
    [InlineData("C x2 x99999999999")]
    [InlineData("V99999999999")]
    [InlineData("CLICK 99999999999")]
    public void A_number_too_long_to_count_is_brought_into_range(string typed)
    {
        var result = QuickOrder.Parse(typed, ArrangementTests.InfosB());

        Assert.All(result.Entries, e =>
        {
            Assert.InRange(e.Repeat.Count, 1, RepeatSpec.MaxCount);
            Assert.InRange(e.Transpose, -ArrangementEntry.MaxLift, ArrangementEntry.MaxLift);
            Assert.InRange(e.LengthBars, 1, ArrangementEntry.MaxGeneratedBars);
        });
    }
}
