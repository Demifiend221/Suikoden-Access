namespace SuikodenAccess;

/// <summary>Suikoden II's side of the story guide: GAME_WORK.event_flag, 256 bytes.</summary>
internal static class Gsd2Story
{
    public static readonly StoryGuide Guide = new()
    {
        Table = "suikoden2_story.txt",
        AgeFile = "SuikodenAccess.story2.txt",
        Reused = b => b is < 2 or 255,
        // The Waterfall is part of the garrison chapter, and its order was played through.
        SamePlace = (step, here) => step == here || (step == "va09" && here == "va01"),
        AlwaysSure = file => file is "va01" or "va09",
        Read = () =>
        {
            var live = EVENTCON.game_work?.event_flag;
            if (live == null) return null;
            var now = new byte[live.Length];
            for (int i = 0; i < now.Length; i++) now[i] = live[i];
            return now;
        },
    };
}
