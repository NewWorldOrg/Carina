namespace Carina.Infrastructure.Streaming;

public interface ILiveCaptionDrawing
{
    Task<CaptionFlowFault?> Drawing { get; }
}
