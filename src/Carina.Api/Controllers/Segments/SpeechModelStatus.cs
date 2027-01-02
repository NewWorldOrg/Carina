using Carina.Domain.Segments;

namespace Carina.Api.Controllers.Segments;

public static class SpeechModelStatus
{
    public static int Of(SpeechModelRefusal refusal) => refusal is SpeechModelRefusal.NoSuchModel ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict;
}
