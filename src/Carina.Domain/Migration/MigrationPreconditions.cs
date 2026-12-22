using Carina.Domain.Encodings;

namespace Carina.Domain.Migration;

public sealed record MigrationPreconditions
{
    public MigrationPreconditions(
        MigrationRootStanding newRoot,
        EncodeUnaskedStanding whereEncodesGo,
        MigrationCarryStanding carrying)
    {
        NewRoot = Enum.IsDefined(newRoot)
            ? newRoot
            : throw new ArgumentOutOfRangeException(
                nameof(newRoot),
                newRoot,
                "How the new root stands is one of the things a run knows to name.");
        Carrying = Enum.IsDefined(carrying)
            ? carrying
            : throw new ArgumentOutOfRangeException(
                nameof(carrying),
                carrying,
                "What a link into the new root would meet is one of the things a run knows to name.");
        WhereEncodesGo = Enum.IsDefined(whereEncodesGo)
            ? whereEncodesGo
            : throw new ArgumentOutOfRangeException(
                nameof(whereEncodesGo),
                whereEncodesGo,
                "Whether an artefact has somewhere to go is one of the things a run knows to name.");
    }

    public MigrationRootStanding NewRoot { get; }

    public EncodeUnaskedStanding WhereEncodesGo { get; }

    public MigrationCarryStanding Carrying { get; }

    public MigrationHindrance? Hindering(MigrationPass pass)
    {
        if (pass is not MigrationPass.ForReal)
        {
            return null;
        }

        if (NewRoot is not MigrationRootStanding.Empty)
        {
            return MigrationHindrance.TheNewRootIsNotEmptyOrNotThere;
        }

        if (WhereEncodesGo is not EncodeUnaskedStanding.Settled)
        {
            return MigrationHindrance.NothingSettlesWhereEncodesGo;
        }

        return MigrationFindings.WouldStopARunForReal(MigrationFindings.Of(Carrying))
            ? MigrationHindrance.NoLinkCanBeMade
            : null;
    }
}
