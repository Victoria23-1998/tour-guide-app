using TourGuide.Api.Stories;

namespace TourGuide.Api.Tests;

public class StoryFallbackTests
{
    [Fact]
    public void Shorten_KeepsAShortText()
    {
        Assert.Equal("Una plaza.", StoryFallback.Shorten("  Una plaza.  ", 50));
    }

    [Fact]
    public void Shorten_CutsAfterTheLastSentenceThatFits()
    {
        var text = "Primera frase aquí. Segunda frase aquí. Tercera frase que no cabe.";

        Assert.Equal("Primera frase aquí. Segunda frase aquí.", StoryFallback.Shorten(text, 50));
    }

    [Fact]
    public void Shorten_DoesNotCutInsideANumber()
    {
        var text = "La torre mide unos 1.5 kilómetros de altura y tiene muchas ventanas pequeñas.";

        var shortened = StoryFallback.Shorten(text, 30);

        Assert.Equal("La torre mide unos 1.5…", shortened);
    }

    [Fact]
    public void ForSpeech_RemovesPronunciationGuidesAndAsides()
    {
        var text = "Madrid (pronunciación en AFI: [maˈðɾið]) es la capital de España (desde 1561), "
                   + "y su ciudad más poblada [1].";

        Assert.Equal("Madrid es la capital de España, y su ciudad más poblada.", StoryFallback.ForSpeech(text));
    }

    [Fact]
    public void ForSpeech_TurnsFootnoteGapsIntoSpaces()
    {
        var text = "La residencia de los reyes de España​y del presidente,​​ en Madrid.";

        Assert.Equal("La residencia de los reyes de España y del presidente, en Madrid.", StoryFallback.ForSpeech(text));
    }

    [Fact]
    public void Shorten_CutsAtASpace_WhenNoSentenceEndsInTime()
    {
        var text = "Una frase muy larga sin ningún punto que siga y siga sin parar nunca jamás";

        Assert.Equal("Una frase muy larga sin…", StoryFallback.Shorten(text, 25));
    }
}
