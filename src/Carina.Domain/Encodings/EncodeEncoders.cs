using Carina.Domain.Machines;

namespace Carina.Domain.Encodings;

public static class EncodeEncoders
{
    public static bool OnTheCard(EncodeEncoder encoder) => EncodeShapes.Named(encoder) is not EncodeEncoder.Software;

    public static CardKind? CardOf(EncodeEncoder encoder)
        => EncodeShapes.Named(encoder) switch
        {
            EncodeEncoder.Vaapi => CardKind.Vaapi,
            EncodeEncoder.Nvenc => CardKind.Nvenc,
            _ => null,
        };

    public static EncodeEncoder On(CardKind card)
        => CardKinds.Named(card) is CardKind.Nvenc ? EncodeEncoder.Nvenc : EncodeEncoder.Vaapi;

    public static EncodeEncoderChoice Chosen(EncodeEncoder encoder)
        => EncodeShapes.Named(encoder) switch
        {
            EncodeEncoder.Vaapi => EncodeEncoderChoice.Vaapi,
            EncodeEncoder.Nvenc => EncodeEncoderChoice.Nvenc,
            _ => EncodeEncoderChoice.Software,
        };

    public static EncodeEncoder? Named(EncodeEncoderChoice choice)
        => EncodeShapes.Named(choice) switch
        {
            EncodeEncoderChoice.Software => EncodeEncoder.Software,
            EncodeEncoderChoice.Vaapi => EncodeEncoder.Vaapi,
            EncodeEncoderChoice.Nvenc => EncodeEncoder.Nvenc,
            _ => null,
        };

    public static EncodeEncoder Asked(EncodeEncoderChoice choice, EncodeEncoder deployed, CardKind card)
    {
        if (Named(choice) is not { } named)
        {
            return EncodeShapes.Named(deployed);
        }

        return CardOf(named) is { } chosenCard && chosenCard != CardKinds.Named(card) ? EncodeShapes.Named(deployed) : named;
    }
}
