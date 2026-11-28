// SPDX-License-Identifier: AGPL-3.0-or-later
using RECompose.Core.Controls;
using RECompose.Core.Planning;

namespace RECompose.Core.Tests.Controls;

// What a binding remembers beyond its action and input (M11).
public class ControlBindingSettingsTests
{
    [Fact]
    public void A_binding_keeps_its_timing_count_and_lock_choice_when_saved()
    {
        var path = Path.Combine(Path.GetTempPath(), "rec-bind-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new Core.Persistence.DataStore(path);
            var binding = new ControlBinding(ControlAction.RepeatTimes, new ControlInput { Kind = ControlKind.Note, Channel = 1, Number = 40 })
            {
                Timing = JumpTiming.NextBar,
                Count = 3,
                AllowInLock = true,
            };
            store.SaveSettings(new Core.Settings.AppSettings { GlobalBindings = [binding] });

            var back = store.LoadSettings().GlobalBindings!.Single();
            Assert.Equal(ControlAction.RepeatTimes, back.Action);
            Assert.Equal(JumpTiming.NextBar, back.Timing);
            Assert.Equal(3, back.Count);
            Assert.True(back.AllowInLock);
        }
        finally
        {
            try
            {
                Directory.Delete(path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) // Windows: a file still open
            {
            }
        }
    }
}
