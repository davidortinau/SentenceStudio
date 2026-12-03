namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 481: stored terms that one text lists (the plan insight's words to review, on every
/// native head) are listed without the white space they were stored with, in their order, and
/// one that is only white space is left out.
/// </summary>
public sealed class NativeShownTermTests
{
    [Fact]
    public void Listed_TermsStoredWithWhiteSpace_AreListedWithoutIt_InTheirOrder()
    {
        var listed = NativeShownTerm.Listed(["죽다\n", " kitchen", "rainy season\r\n", "많다"]);

        Assert.Equal(["죽다", "kitchen", "rainy season", "많다"], listed);
        Assert.Equal("죽다, kitchen, rainy season, 많다", string.Join(", ", listed));
    }

    [Fact]
    public void Listed_ATermThatIsOnlyWhiteSpaceOrMissing_IsLeftOut()
    {
        Assert.Equal(["죽다", "kitchen"],
            NativeShownTerm.Listed(["죽다", "  ", "\n", null, "", "kitchen"]));
        Assert.Empty(NativeShownTerm.Listed(["\n", "  "]));
        Assert.Empty(NativeShownTerm.Listed(null));
    }

    [Fact]
    public void Listed_WhiteSpaceInsideATerm_IsKept()
    {
        Assert.Equal(["rainy season"], NativeShownTerm.Listed([" rainy season "]));
    }
}
