using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Galpão com ponte rolante (25/12): com as combinações da NBR 8681 acima do limite dos critérios, a verificação dizia só
// "calcule com uma combinação última". A tela e a barra de status agora dão o motivo.
public sealed class CombinationLimitScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Beam()
    {
        var m = new StructuralModel { Criteria = new ProjectCriteria { Code = "NBR8681:2025", Level = CriteriaLevel.Advanced } };
        m.Criteria.Options["limite"] = "2";
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 6, 0, 0);
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var member = m.AddMember(new Member(1, a, b, new Section("viga", 0.008, 1.5e-4, 1e-5, 1e-7),
            new Material("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel }));
        foreach (var (name, nature) in new[] { ("G", LoadNature.Permanent), ("Q", LoadNature.Variable), ("V", LoadNature.Wind) })
        {
            var c = new LoadCase(name) { Nature = nature };
            c.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -1));
            m.AddLoadCase(c);
        }

        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Checks_screen_and_status_say_the_combinations_were_not_generated()
    {
        _s.Vm.Session.OpenJson(Beam());
        _s.Vm.RunAnalysisNow();
        var why = _s.L["checks.combinationsNotGenerated"];
        Assert.EndsWith(why, _s.Vm.Message, StringComparison.Ordinal);

        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        Assert.Equal(why, _s.Vm.MemberChecks!.Message);
        Assert.Empty(_s.Vm.MemberChecks!.Rows);
    }
}
