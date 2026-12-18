using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Infrastructure.Migration;

namespace Carina.Infrastructure.Tests.Unit.Infra.Migration;

[Trait("Category", "Unit")]
public sealed class MigrationEncodeSettingsTests
{
    [Fact(DisplayName = "the roots a run can encode into are the ones the installation declares for its encodes, under the names it gives them")]
    public void TheRootsAreTheOnesTheInstallationDeclaresForItsEncodes()
    {
        Assert.True(MigrationEncodeSettings.TryRead(
            Declaring(held: "encodes=/srv/encodes;spare=/srv/spare"),
            out MigrationEncodeSettings? read,
            out _));

        Assert.NotNull(read);
        Assert.Equal(["encodes", "spare"], read.Encodes.OutputRoots.Select(held => held.Root.Value));
    }

    [Fact(DisplayName = "an installation that declares no root for its encodes is read as holding none, so a run can say so")]
    public void AnInstallationThatDeclaresNoRootHoldsNone()
    {
        Assert.True(MigrationEncodeSettings.TryRead(Declaring(), out MigrationEncodeSettings? read, out _));

        Assert.NotNull(read);
        Assert.Empty(read.Encodes.OutputRoots);
        Assert.Equal(MachineSettings.TheRenderNode, read.Machine.RenderNode);
    }

    [Fact(DisplayName = "the card is the one the encodes or the live transcodes are deployed on, as the application agrees it")]
    public void TheCardIsTheOneTheInstallationIsDeployedOn()
    {
        Assert.True(MigrationEncodeSettings.TryRead(
            Declaring(prefer: "Software", livePrefer: "Nvenc", renderNode: "/dev/dri/renderD129"),
            out MigrationEncodeSettings? read,
            out _));

        Assert.NotNull(read);
        Assert.Equal(CardKind.Nvenc, read.Machine.Card);
        Assert.Equal(EncodeEncoder.Software, read.Encodes.Prefer);
        Assert.Equal("/dev/dri/renderD129", read.Machine.RenderNode);
    }

    [Fact(DisplayName = "a declaration that cannot be read is refused with the variables that make it up")]
    public void ADeclarationThatCannotBeReadIsRefused()
    {
        Assert.False(MigrationEncodeSettings.TryRead(
            Declaring(prefer: "Abacus"),
            out MigrationEncodeSettings? read,
            out string problem));

        Assert.Null(read);
        Assert.Contains(MigrationEncodeSettings.PreferVariable, problem, StringComparison.Ordinal);
    }

    private static Func<string, string?> Declaring(
        string? held = null,
        string? prefer = null,
        string? livePrefer = null,
        string? renderNode = null)
        => variable => variable switch
        {
            MigrationEncodeSettings.HeldVariable => held,
            MigrationEncodeSettings.PreferVariable => prefer,
            MigrationEncodeSettings.LivePreferVariable => livePrefer,
            MigrationEncodeSettings.RenderNodeVariable => renderNode,
            _ => null,
        };
}
