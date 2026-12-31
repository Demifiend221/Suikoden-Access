namespace SuikodenAccess;

/// <summary>Suikoden I's side of the story guide: the "tmp" event flags, which in
/// spite of their name hold the whole story. Their numbers rise with the plot.</summary>
internal static class Gsd1Story
{
    public static readonly StoryGuide Guide = new()
    {
        Table = "suikoden1_story.txt",
        AgeFile = "SuikodenAccess.story1.txt",
        FlagsInOrder = true,
        Read = Gsd1Flags.ReadAll,
    };
}
