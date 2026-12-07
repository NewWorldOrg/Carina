using System.Runtime.Versioning;

using Carina.Domain.Machines;
using Carina.Infrastructure.Machines;

using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Machines;

[SupportedOSPlatform("linux")]
[Trait("Category", "Material")]
public sealed class MachineCapabilityReaderMaterialTests
{
    private static Task<MachineCapabilities> Reading()
        => new MachineCapabilityReader(new MachineSettings(), TimeProvider.System, NullLogger<MachineCapabilityReader>.Instance).ReadAsync(CancellationToken.None);

    [Fact(DisplayName = "the build the application runs encodes H.264 on the processor")]
    public async Task TheBuildTheApplicationRunsEncodesH264OnTheProcessor()
        => Assert.True((await Reading()).Has(Faculty.EncodeH264OnTheProcessor));

    [Fact(DisplayName = "the build the application runs has no libx265, so H.265 is the card's alone")]
    public async Task TheBuildTheApplicationRunsHasNoSoftwareH265()
        => Assert.False((await Reading()).Has(Faculty.EncodeH265OnTheProcessor));

    [Fact(DisplayName = "the build the application runs decodes ARIB captions")]
    public async Task TheBuildTheApplicationRunsDecodesAribCaptions()
        => Assert.True((await Reading()).Has(Faculty.DecodeAribCaptions));

    [Fact(DisplayName = "a machine with no card handed to it reads as one, rather than failing")]
    public async Task AMachineWithNoCardHandedToItReadsAsOneRatherThanFailing()
    {
        MachineCapabilities can = await Reading();

        Assert.Contains(can.Card, Enum.GetValues<CardStanding>());
        Assert.Equal(can.CardIsUsable, can.Has(Faculty.EncodeH264OnTheCard));
        if (can.CardIsUsable)
        {
            Assert.Equal(string.Empty, can.Note);
        }
        else
        {
            Assert.NotEmpty(can.Note);
        }
    }

    [Fact(DisplayName = "H.265 on the card is claimed exactly when a frame is actually encoded with hevc_vaapi on this machine")]
    public async Task H265OnTheCardIsClaimedExactlyWhenAFrameIsEncodedWithIt()
    {
        MachineCapabilities can = await Reading();
        ProgrammeSaid tried = await AnotherProgramme.SayAsync(
            new MachineSettings().Programme,
            VaapiProbeInvocation.Arguments(MachineSettings.TheRenderNode, FfmpegFaculties.H265OnVaapi),
            TimeSpan.FromSeconds(30),
            TimeProvider.System,
            CancellationToken.None);

        Assert.Equal(tried.Ran && tried.ExitCode is 0, can.Has(Faculty.EncodeH265OnTheCard));
    }

    [Fact(DisplayName = "AV1 on the card is claimed exactly when a frame is actually encoded with av1_vaapi on this machine")]
    public async Task Av1OnTheCardIsClaimedExactlyWhenAFrameIsEncodedWithIt()
    {
        MachineCapabilities can = await Reading();
        ProgrammeSaid tried = await AnotherProgramme.SayAsync(
            new MachineSettings().Programme,
            VaapiProbeInvocation.Arguments(MachineSettings.TheRenderNode, FfmpegFaculties.Av1OnVaapi),
            TimeSpan.FromSeconds(30),
            TimeProvider.System,
            CancellationToken.None);

        Assert.Equal(can.CardIsUsable && tried.Ran && tried.ExitCode is 0, can.Has(Faculty.EncodeAv1OnTheCard));
    }

    [Fact]
    public async Task WhatThisMachineSaysNamesNoPathOnIt()
        => Assert.DoesNotContain('/', (await Reading()).Note);
}
