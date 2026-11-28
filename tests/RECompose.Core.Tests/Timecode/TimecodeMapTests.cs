// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Arrangements;
using RECompose.Core.Planning;
using RECompose.Core.Tests.Arrangements;
using RECompose.Core.Timecode;
using RECompose.Core.Timing;

namespace RECompose.Core.Tests.Timecode;

// Plan time to timecode (M11): source time for lyrics and cues that follow the recording, heard time otherwise.
public class TimecodeMapTests
{
    private static readonly TempoGrid B = Sections.SectionTests.B;
    private const double DurationB = Sections.SectionTests.DurationB;
    private const long Start = 108000; // 01:00:00:00 at 30 fps
    private const double Fps = 30;

    private static SongPlan Plan(string order, double tempoFactor = 1)
    {
        var infos = ArrangementTests.InfosB();
        var parsed = QuickOrder.Parse(order, infos);
        Assert.False(parsed.HasProblems);
        var arrangement = new Arrangement { Id = "x", Name = "x", Entries = [.. parsed.Entries] };
        return PlanBuilder.Build(B, infos, DurationB, arrangement, null, new PlanOptions { TempoFactor = tempoFactor });
    }

    private static IReadOnlyList<TimecodePiece> Map(SongPlan plan, TimecodeFollows follows = TimecodeFollows.AsWritten, TimecodeTempoMode tempo = TimecodeTempoMode.FollowTempo)
        => TimecodeMap.Build(plan, TimecodeRate.Fps30, follows, tempo, Start);

    private static PlanItem Section(SongPlan plan, int nth) => plan.Items.Where(i => i.Kind == PlanItemKind.Section).ElementAt(nth);

    [Fact]
    public void As_written_a_section_always_has_the_timecode_of_its_place_in_the_recording()
    {
        var plan = Plan("V1 C1 V2");
        var map = Map(plan);
        foreach (var item in plan.Items.Where(i => i.Kind == PlanItemKind.Section))
            Assert.Equal(Start + item.SrcStart * Fps, TimecodeMap.FrameAt(map, item.PlanStart)!.Value, 6);
    }

    [Fact]
    public void A_count_in_before_zero_has_no_timecode_and_bar_one_does_not_jump_back()
    {
        var infos = ArrangementTests.InfosB();
        var parsed = QuickOrder.Parse("V1 C1", infos);
        var arrangement = new Arrangement { Id = "x", Name = "x", Entries = [.. parsed.Entries] };
        var plan = PlanBuilder.Build(B, infos, DurationB, arrangement, null, new PlanOptions { CountIn = RECompose.Core.Services.CountInMode.Generated, CountInBars = 2 });
        var countIn = plan.Items.First(i => i.Length > 0);
        Assert.Equal(PlanItemKind.CountIn, countIn.Kind);

        var map = TimecodeMap.Build(plan, TimecodeRate.Fps30, TimecodeFollows.AsWritten, TimecodeTempoMode.FollowTempo, 0);
        var first = Section(plan, 0);
        Assert.DoesNotContain(map, p => p.Locate);
        Assert.Equal(first.SrcStart * Fps, TimecodeMap.FrameAt(map, first.PlanStart)!.Value, 6);
        Assert.True(map[0].PlanStart >= countIn.PlanStart && map[0].StartFrame >= 0);
    }

    [Fact]
    public void As_written_a_repeated_chorus_repeats_its_timecode_and_is_a_locate()
    {
        var plan = Plan("V1 C1 C1 V2");
        var map = Map(plan);
        var first = Section(plan, 1);
        var second = Section(plan, 2);
        Assert.Equal(first.SrcStart, second.SrcStart);
        Assert.Equal(TimecodeMap.FrameAt(map, first.PlanStart)!.Value, TimecodeMap.FrameAt(map, second.PlanStart)!.Value, 6);
        Assert.Contains(map, p => p.Locate && Math.Abs(p.PlanStart - second.PlanStart) < 1e-6);
    }

    [Fact]
    public void As_written_a_skipped_section_makes_the_timecode_jump_forward()
    {
        var plan = Plan("V1 V2"); // fixture B writes Verse 1, Chorus, Verse 2 in that order: the chorus is skipped
        var map = Map(plan);
        var jump = Assert.Single(map, p => p.Locate);
        Assert.True(jump.StartFrame > TimecodeMap.FrameAt(map, jump.PlanStart - 1e-6)!.Value + 1);
    }

    [Fact]
    public void As_heard_the_timecode_counts_plan_time_straight_through_a_repeat()
    {
        var plan = Plan("V1 C1 C1 V2");
        var map = Map(plan, TimecodeFollows.AsHeard);
        Assert.Single(map);
        Assert.False(map[0].Locate);
        Assert.Equal(Start + plan.DurationSec * Fps, TimecodeMap.FrameAt(map, plan.DurationSec)!.Value, 6);
    }

    [Fact]
    public void At_a_changed_tempo_source_timecode_runs_at_the_changed_speed_or_at_normal_speed_relocated_each_section()
    {
        var plan = Plan("V1 C1 V2", tempoFactor: 0.9);
        // A plan second lasts 1/0.9 real seconds, and plan seconds are source seconds: a slide stays on its line.
        Assert.All(Map(plan), p => Assert.Equal(Fps, p.FramesPerPlanSec, 9));
        // Normal speed: 30 frames per real second, so 30 / 0.9 per plan second.
        var normal = Map(plan, tempo: TimecodeTempoMode.Normal);
        Assert.All(normal, p => Assert.Equal(Fps / 0.9, p.FramesPerPlanSec, 9));
        foreach (var item in plan.Items.Where(i => i.Kind == PlanItemKind.Section))
            Assert.Equal(Start + item.SrcStart * Fps, TimecodeMap.FrameAt(normal, item.PlanStart)!.Value, 6); // relocated to the recording at each section
    }

    [Fact]
    public void As_heard_a_changed_tempo_is_real_time()
    {
        var plan = Plan("V1 C1 V2", tempoFactor: 0.9);
        var map = Map(plan, TimecodeFollows.AsHeard);
        Assert.Equal(Start + plan.DurationSec / 0.9 * Fps, TimecodeMap.FrameAt(map, plan.DurationSec)!.Value, 6);
    }

    [Fact]
    public void A_service_gives_each_song_its_own_start_an_hour_apart_unless_it_has_an_offset()
    {
        var songs = new (long? Offset, double DurationSec)[] { (null, 200), (null, 180), (45_000, 240), (null, 100) };
        var hour = 108000L;
        var starts = TimecodeMap.Starts(TimecodeRate.Fps30, TimecodeServiceTiming.EachSongFromItsOwnStart, Start, hour, songs);
        Assert.Equal([Start, Start + hour, 45_000, Start + 3 * hour], starts);
    }

    [Fact]
    public void A_continuous_service_runs_each_song_on_from_the_end_of_the_last()
    {
        var songs = new (long? Offset, double DurationSec)[] { (null, 10), (null, 20) };
        var starts = TimecodeMap.Starts(TimecodeRate.Fps30, TimecodeServiceTiming.Continuous, Start, 108000, songs);
        Assert.Equal([Start, Start + 300], starts);
    }

    [Fact]
    public void A_locate_finds_the_place_in_the_plan_where_the_counter_reaches_that_frame()
    {
        var plan = Plan("V1 C1 C1 V2");
        var map = Map(plan);
        var chorus = Section(plan, 1);
        var frame = Start + (chorus.SrcStart + 2) * Fps;

        // The chorus plays twice: a locate from the start finds the first pass, from the second pass's start the second.
        var first = TimecodeMap.PlanAt(map, frame)!.Value;
        Assert.Equal(chorus.PlanStart + 2, first, 6);
        var later = TimecodeMap.PlanAt(map, frame, Section(plan, 2).PlanStart)!.Value;
        Assert.Equal(Section(plan, 2).PlanStart + 2, later, 6);
        Assert.Null(TimecodeMap.PlanAt(map, 5)); // before anything this plan counts
    }

    [Fact]
    public void Keeping_on_counting_after_a_jump_does_not_relocate()
    {
        var plan = Plan("V1 C1 C1 V2");
        var map = TimecodeMap.Build(plan, TimecodeRate.Fps30, TimecodeFollows.AsWritten, TimecodeTempoMode.FollowTempo, Start, relocateOnJump: false);
        Assert.Single(map);
        Assert.False(map[0].Locate);
    }
}
