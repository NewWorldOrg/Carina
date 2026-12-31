using Carina.Domain.Base;

namespace Carina.Domain.Segments;

public sealed class SpeechModelId(string value) : CommonValueObject<string>(value);
