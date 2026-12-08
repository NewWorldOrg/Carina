using Carina.Domain.Encodings;
using Carina.Infrastructure.Encodings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class FfmpegComplaintTests
{
    [Theory(DisplayName = "a disk that is full is its own reason, and everything else the programme refused")]
    [InlineData("av_interleaved_write_frame(): No space left on device", EncodeFailure.NotEnoughRoom)]
    [InlineData("Error writing trailer: no space left on device", EncodeFailure.NotEnoughRoom)]
    [InlineData("Invalid data found when processing input", EncodeFailure.FfmpegExitedNonZero)]
    [InlineData("", EncodeFailure.FfmpegExitedNonZero)]
    public void ADiskThatIsFullIsItsOwnReason(string complained, EncodeFailure expected)
        => Assert.Equal(expected, FfmpegComplaint.Classified(complained));

    [Theory(DisplayName = "a programme ended by a signal is not classified by what it wrote last")]
    [InlineData(137)]
    [InlineData(143)]
    public void AProgrammeEndedByASignalIsNotClassifiedByWhatItWroteLast(int code)
        => Assert.Equal(
            EncodeFailure.FfmpegExitedNonZero,
            FfmpegComplaint.Classified(code, "av_interleaved_write_frame(): No space left on device"));

    [Fact(DisplayName = "a programme that exited by itself is classified by what it wrote")]
    public void AProgrammeThatExitedByItselfIsClassifiedByWhatItWrote()
        => Assert.Equal(
            EncodeFailure.NotEnoughRoom,
            FfmpegComplaint.Classified(1, "av_interleaved_write_frame(): No space left on device"));
}
