using Carina.Domain.Programmes;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class AnimeGenreTests
{
    [Theory(DisplayName = "BR-CD-024: a programme is anime when that is the first of its genres, whatever its sort, and only may be one when it is a later genre, an animated film, or no genre is known")]
    [InlineData(new[] { 7, 0 }, true, true)]
    [InlineData(new[] { 7, 2, 0, 0 }, true, true)]
    [InlineData(new[] { 5, 0, 7, 0 }, false, true)]
    [InlineData(new[] { 6, 2 }, false, true)]
    [InlineData(new[] { 6, 0 }, false, false)]
    [InlineData(new[] { 0, 0, 5, 2 }, false, false)]
    [InlineData(new int[0], false, true)]
    public void AnAnimeIsToldByItsGenres(int[] genres, bool leads, bool possible)
    {
        ProgrammeGenre[] told = [.. genres.Chunk(2).Select(genre => new ProgrammeGenre(genre[0], genre[1]))];

        Assert.Equal((leads, possible), (AnimeGenre.Leads(told), AnimeGenre.IsPossible(told)));
    }

    [Fact(DisplayName = "the genres are handed over")]
    public void TheGenresAreHandedOver()
    {
        Assert.Throws<ArgumentNullException>(() => AnimeGenre.Leads(null!));
        Assert.Throws<ArgumentNullException>(() => AnimeGenre.IsPossible(null!));
    }
}
