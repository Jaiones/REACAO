using Xunit;
using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.Editor.Tests;

/// <summary>Bloco de uma ou duas estacas travado por viga baldrame: equilíbrio do nó, M na viga = H·h fora da linha das estacas.</summary>
public class CapTiesTests
{
    private static readonly IReadOnlyList<FoundationLoad> Loads = [new("ELS", false, 350, 14, 0, 0, 7), new("ELU", true, 500, 20, 0, 0, 10)];

    private static MemberCheckResult Check(bool alongY, bool alongX, IReadOnlyList<FoundationLoad> loads, IReadOnlyList<FoundationPile> piles, double rotation = 0, bool hinged = false)
    {
        var m = new StructuralModel();
        var concrete = Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var foot = m.AddNode(1, 0, 0, 0);
        m.AddMember(new Member(1, foot, m.AddNode(2, 0, 0, 3), new RectangleSection(0.3, 0.3).ToCoreSection(), concrete));
        foreach (var (id, x, y, on) in new[] { (3, 0.0, 4.0, alongY), (4, 4.0, 0.0, alongX) })
        {
            if (!on)
                continue;
            var far = m.AddNode(id, x, y, 0);
            m.AddMember(new Member(id, foot, far, new RectangleSection(0.2, 0.4).ToCoreSection(), concrete) { ConnectionAtStart = hinged ? EndConnection.Pinned : EndConnection.Rigid });
            m.AddSupport(Support.Fixed(far));
        }

        m.AddSupport(Support.Fixed(foot));
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.3, 0.3)], 1.8, 0.7, 0.8, 0.05, 30_000) { Piles = piles, PileDiameter = 0.3, PileCapacity = 400, Rotation = rotation, FillHeight = 0 };
        m.Foundations = [f];
        return FoundationChecks.Check(m, f, _ => loads);
    }

    private static readonly FoundationPile[] Two = [new(-0.5, 0), new(0.5, 0)];

    [Fact]
    public void The_grade_beam_takes_the_moment_off_the_pile_line()
    {
        // Hb = 10 kN a 0,80 m das estacas: 8 kN·m fora da linha. Sem viga na direção, o bloco reprova.
        foreach (var bad in new[] { Check(false, false, Loads, Two), Check(false, true, Loads, Two), Check(true, false, Loads, Two, hinged: true) })
            Assert.Contains(bad.Notes, n => n.Id == "ESTACAS_EM_LINHA");
        foreach (var ok in new[] { Check(true, false, Loads, Two), Check(false, true, [new("ELS", false, 350, 14, 0, 0, -7), new("ELU", true, 500, 20, 0, 0, -10)], Two, Math.PI / 2) })
        {
            Assert.DoesNotContain(ok.Notes, n => n.Id == "ESTACAS_EM_LINHA");
            Assert.Contains("8,0 kN·m", Assert.Single(ok.Notes, n => n.Id == "TRAVAMENTO_BALDRAME").Message);
            // Na linha nada muda: R = N/2 + M/s.
            var w = ok.Checks.Single(c => c.Id == "ESTACAS").Trail.Symbols;
            Assert.Equal((350 + w.Single(s => s.Name == "W").Value) / 2 + 14 / 1.0, w.Single(s => s.Name == "Rmáx").Value, 6);
            Assert.True(ok.Checks.All(c => double.IsFinite(c.Utilization)));
        }

        // Momento do apoio engastado fora da linha: a viga não o recebeu no cálculo, e o bloco segue reprovado.
        Assert.Contains(Check(true, false, [new("ELS", false, 350, 0, 5), new("ELU", true, 500, 0, 7)], Two).Notes, n => n.Id == "ESTACAS_EM_LINHA");
        // Sem horizontal não há o que levar.
        Assert.DoesNotContain(Check(true, false, [new("ELS", false, 350), new("ELU", true, 500)], Two).Notes, n => n.Id == "TRAVAMENTO_BALDRAME");
    }

    [Fact]
    public void One_pile_needs_beams_both_ways()
    {
        IReadOnlyList<FoundationLoad> both = [new("ELS", false, 250, 0, 0, 4, 7), new("ELU", true, 350, 0, 0, 5, 10)];
        Assert.Contains(Check(true, false, both, [new(0, 0)]).Notes, n => n.Id == "BIELAS_NAO_APLICAVEIS");
        var r = Check(true, true, both, [new(0, 0)]);
        Assert.Contains(r.Checks, c => c.Id == "BLOCO_UMA_ESTACA");
        var note = Assert.Single(r.Notes, n => n.Id == "TRAVAMENTO_BALDRAME").Message;
        Assert.Contains("4,0 kN·m", note);
        Assert.Contains("8,0 kN·m", note);
    }
}
