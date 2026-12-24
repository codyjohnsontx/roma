using Roma.Core.Days;

namespace Roma.App.Tests;

/// <summary>
/// A screen test with nine days of use behind it. It starts on Monday, December 14, 2026 and today is Tuesday, December 22.
/// </summary>
public abstract class PastDaysTest : ScreenTest
{
    protected static DateOnly Dec(int day) => new(2026, 12, day);

    /// <summary>
    /// Fills the days from December 14 to today through the same rules the app uses:
    /// - Practice guitar (every day, 30 min) is done on five of the last seven days, with 30 minutes logged on Sunday
    ///   and an hour each on Monday and today.
    /// - Stretch (every day) is done yesterday only. Inbox to zero (every day) is done from December 14 to 18.
    /// - Call the bank is added on December 14 and done on December 16.
    /// - Write release notes is added yesterday with 50 minutes logged and is still open.
    /// - Nothing is touched on Saturday, December 19.
    /// </summary>
    protected void SeedNineDays()
    {
        GoTo(Dec(14));
        Seed(list =>
        {
            var personal = list.AddSection("Personal").Id;
            var work = list.AddSection("Work").Id;
            list.AddRoutineItem(Dec(14), personal, "Practice guitar", TimerSetup.Countdown(30));
            list.AddRoutineItem(Dec(14), personal, "Stretch");
            list.AddOneOffItem(Dec(14), personal, "Call the bank");
            list.AddRoutineItem(Dec(14), work, "Inbox to zero");
        });
        Done(14, "Inbox to zero");
        Done(15, "Inbox to zero");
        Done(16, "Inbox to zero", "Practice guitar", "Call the bank");
        Done(17, "Inbox to zero", "Practice guitar");
        Done(18, "Inbox to zero", "Practice guitar");
        Done(20, "Practice guitar");
        GoTo(Dec(21));
        Seed(list => list.AddOneOffItem(Dec(21), list.Sections.Single(s => s.Name == "Work").Id, "Write release notes"));
        Done(21, "Practice guitar", "Stretch");
        GoTo(Dec(22));
        Log("Practice guitar", 20, 30);
        Log("Practice guitar", 21, 60);
        Log("Practice guitar", 22, 60);
        Log("Write release notes", 21, 50);
    }

    /// <summary>
    /// Saturday, December 19 has two items with long names in a section with a long name, one done with a long time logged.
    /// The routine item is stopped on Sunday and the other one was done, so Sunday and Monday have nothing on the list.
    /// </summary>
    protected void SeedLongNamesThenNothing()
    {
        GoTo(Dec(19));
        Seed(list =>
        {
            var section = list.AddSection("A section with a long name that has to wrap at the smallest size").Id;
            var notes = list.AddOneOffItem(Dec(19), section, "Write the release notes for the December update and send them round");
            list.AddRoutineItem(Dec(19), section, "Practice the guitar piece for the concert slowly with a metronome");
            list.SetDone(Dec(19), ItemKind.OneOff, notes.Id, true);
        });
        Log("Write the release notes for the December update and send them round", 19, 135);
        GoTo(Dec(20));
        Seed(list => list.StopRepeating(Dec(20), list.RoutineItems.Single().Id));
        GoTo(Dec(22));
    }

    /// <summary>Goes to a day of December and checks the items off there.</summary>
    protected void Done(int decemberDay, params string[] titles)
    {
        GoTo(Dec(decemberDay));
        Seed(list =>
        {
            foreach (var item in list.GetToday().Sections.SelectMany(s => s.Items).Where(i => titles.Contains(i.Title)))
            {
                list.SetDone(Dec(decemberDay), item.Kind, item.Id, true);
            }
        });
    }

    /// <summary>Logs focus time for an item on a day of December.</summary>
    protected void Log(string title, int decemberDay, int minutes)
    {
        var item = SavedChecklist().GetDay(Dec(decemberDay)).Sections.SelectMany(s => s.Items).Single(i => i.Title == title);
        SeedTime(item.Kind, item.Id, Dec(decemberDay), minutes);
    }
}
