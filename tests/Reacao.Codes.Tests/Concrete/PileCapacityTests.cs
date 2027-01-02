using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Capacidade da estaca pelo SPT e fuste (NBR 6122:2019, 6.2.1.2.1, 8.2.1.2 e 8.6.3); formato 64 (ADR 0288).</summary>
public class PileCapacityTests
{
    private static readonly int[] Log = [3, 4, 4, 5, 6, 6, 7, 7, 7, 6, 6, 7, 8, 8, 9, 9, 10, 10, 11, 13, 15, 30];

    private static PileDesign Pile(PileType type, double length, IEnumerable<int> n, SoilType soil = SoilType.SiltyClay) => new(type, length, [.. n.Select(x => new SptReading(x, soil))]);

    // D. S. de Sousa, Trabalho final CEAD, UFMG, 2018 (repositorio.ufmg.br/handle/1843/51940): estaca escavada de 60 cm com 20 m em argila
    // siltosa, sondagem da Figura 20 (p. 43). Tabelas 12 e 14 (p. 44 e 46), 20 m: Aoki-Velloso Rl = 367,69 e Rp = 269,55 kN; Décourt-Quaresma
    // Rp = 374,92 kN. O Rl dele por Décourt usa também as leituras junto à ponta (1.005 kN); o método as tira (Cintra e Aoki, 2010), daí a conta
    // fechada abaixo, com a média de N1 a N18 (122/18) e 19 m de fuste, sem o primeiro metro do terreno.
    [Fact]
    public void BoredPileMatchesThePublishedExample()
    {
        var r = PileSoilCapacity.Estimate(Pile(PileType.Bored, 20, Log), 0.6, 0)!;
        Assert.Equal(367.69, r[0].Shaft, 0.01);
        Assert.Equal(269.55, r[0].Tip, 0.01);
        Assert.Equal((367.69 + 269.55) / 2, r[0].Allowable, 0.01);
        Assert.Equal(374.92, r[1].Tip, 0.01);
        var shaft = 0.8 * 10 * (122 / 18.0 / 3 + 1) * Math.PI * 0.6 * 19;
        Assert.Equal(shaft, r[1].Shaft, 6);
        Assert.Equal(Math.Min((374.92 + shaft) / 2, 374.92 / 4 + shaft / 1.3), r[1].Allowable, 0.01);
    }

    // gegeo.ufpr.br, aula 8, Décourt-Quaresma: 15 m, 30 cm, N da ponta (23 + 25 + 29)/3 em silte arenoso (C = 250 kN/m²): Rp = 455,6 kN na cravada e
    // 136,7 na hélice contínua, com a área arredondada para 0,071 m².
    [Theory]
    [InlineData(PileType.Precast, 455.6)]
    [InlineData(PileType.ContinuousAuger, 136.7)]
    public void TipResistanceByDecourtQuaresma(PileType type, double expected)
    {
        int[] n = [6, 4, 2, 4, 2, 3, 4, 5, 10, 15, 25, 20, 22, 25, 23, 29, 30, 30];
        var r = PileSoilCapacity.Estimate(Pile(type, 15, n, SoilType.SandySilt), 0.3, 0)![1];
        Assert.Equal(expected * (Math.PI * 0.3 * 0.3 / 4) / 0.071, r.Tip, 1.0);
    }

    [Fact]
    public void TipOfTheAugerPileIsCappedByTheShaftAndShortLogsAreRefused()
    {
        // Areia forte só na ponta: sem o teto de 8.2.1.2, Rp passaria muito de Rl.
        var spt = Log.Take(8).Select(n => new SptReading(n, SoilType.Clay)).Concat(Enumerable.Repeat(new SptReading(50, SoilType.Sand), 4)).ToList();
        Assert.All(PileSoilCapacity.Estimate(new(PileType.ContinuousAuger, 8, spt), 0.5, 1)!, r => Assert.True(r.Tip <= r.Shaft));
        Assert.Null(PileSoilCapacity.Estimate(Pile(PileType.Bored, 22, Log), 0.6, 0));
    }

    private static Foundation Cap(PileDesign pile, double capacity = 400) => new(1, FoundationKind.PileCap, [new(1, 0.4, 0.4)], 2.1, 0.9, 0.6, 0.05, 25_000)
    {
        PileDiameter = 0.4, PileCapacity = capacity, FillHeight = 0.4, Piles = [new(-0.6, 0), new(0.6, 0)], Pile = pile,
    };

    private static MemberCheckResult Check(Foundation f, params FoundationLoad[] loads) => FoundationDesigner.Check(f, _ => loads, _ => (0, 0));

    private static double Value(MemberCheckResult r, string id, string symbol) => r.Checks.Single(c => c.Id == id).Trail.Symbols.First(s => s.Name == symbol).Value;

    [Fact]
    public void CapChecksTheSavedLoadAndTheShaft()
    {
        var pile = Pile(PileType.Bored, 15, Log);
        var soil = PileSoilCapacity.Estimate(pile, 0.4, 1)!.Min(x => x.Allowable);
        var r = Check(Cap(pile), new("ELS", false, 700), new("ELU", true, 980));
        Assert.Equal(400 / soil, r.Checks.Single(c => c.Id == "CAPACIDADE_ESTACA").Utilization, 9);

        // Escavada, CAA II: C25 e γc 3,1. σ = (700 + peso)/2/Ac abaixo de 5 MPa: só a mínima de 0,4 %.
        var area = Math.PI * 0.04;
        var weight = 25 * 2.1 * 0.9 * 0.6 + 18 * 0.4 * (2.1 * 0.9 - 0.16);
        Assert.Equal((700 + weight) / 2 / area / 1000, Value(r, "FUSTE_ESTACA", "σ"), 6);
        Assert.Equal(40 * area, Value(r, "FUSTE_ESTACA", "As,c"), 6);
        // Acima de 5 MPa: Nd = 0,85·fcd·Ac + As·(420 − 0,85·fcd).
        var heavy = Check(Cap(pile), new("ELS", false, 2000), new("ELU", true, 2800));
        var (nd, fcd) = ((2800 + 1.4 * weight) / 2, 0.85 * 25_000 / 3.1);
        Assert.Equal((nd - fcd * area) / (420_000 - fcd) * 1e4, Value(heavy, "FUSTE_ESTACA", "As,c"), 6);
        Assert.Equal(nd / (area * (fcd + 0.04 * (420_000 - fcd))), heavy.Checks.Single(c => c.Id == "FUSTE_ESTACA").Utilization, 9);
        Assert.Contains(heavy.Notes, n => n.Id == "ARMADURA_FUSTE");
    }

    [Fact]
    public void PulledPileAndOutOfRangeDataAreReported()
    {
        var pile = Pile(PileType.Root, 15, Log);
        var r = Check(Cap(pile), new("ELS", false, 100, 300), new("ELU", true, 140, 420));
        var hold = PileSoilCapacity.Estimate(pile, 0.4, 1)!.Min(x => x.Shaft) / 2;
        Assert.Equal(-Value(r, "TRACAO_ESTACA", "Rmín") / hold, r.Checks.Single(c => c.Id == "TRACAO_ESTACA").Utilization, 9);
        Assert.True(Value(r, "FUSTE_ESTACA", "As,t") > 0);

        Assert.Contains(Check(Cap(pile with { Length = 25 }), new("ELS", false, 700), new("ELU", true, 980)).Notes, n => n.Id == "SONDAGEM_CURTA" && n.Kind == CriteriaIssueKind.Error);
        Assert.Contains(Check(Cap(pile with { Type = PileType.Precast }), new("ELS", false, 700), new("ELU", true, 980)).Notes, n => n.Id == "FUSTE_PRE_MOLDADO");
        Assert.NotEmpty(Cap(pile with { Spt = [] }).Validate());
        Assert.NotEmpty((Cap(pile) with { Kind = FoundationKind.Footing, SoilPressure = 200 }).Validate());
    }

    /// <summary>
    /// Rocscience (RSPile), "Reese and Matlock pile response to lateral loading in elastic soil": estaca de 0,6 m e 7,5 m, E = 31 529 MPa,
    /// nh = 30 MN/m³, topo sem giro e 200 kN: 271,1 kN·m no topo.
    /// </summary>
    [Fact]
    public void LateralPileMatchesReeseAndMatlock()
    {
        var ei = 31_529e3 * Math.PI * Math.Pow(0.6, 4) / 64;
        var (t, moment, moved) = PileLateral.Fixed(200, 7.5, ei, 30_000);
        Assert.Equal(1, moment / 271.1, 0.005);
        Assert.Equal(0.93 * 200 * t * t * t / ei, moved!.Value, 9);
        // Curta: estaca rígida presa no bloco, H·2L/3.
        var rigid = PileLateral.Fixed(200, 4, ei, 30_000);
        Assert.Equal(200 * 2 * 4.0 / 3, rigid.Moment, 6);
        Assert.Null(rigid.Displacement);
    }

    /// <summary>AASHTO LRFD, 2020, Tabela 10.7.2.4-1: 0,8, 0,4 e 0,3 a 3 diâmetros; 1,0, 0,85 e 0,7 a 5.</summary>
    [Fact]
    public void FrontPileTakesMoreOfTheForce()
    {
        static double P(double m) => Math.Pow(m, 0.6);
        (double, double)[] Grid(double s) => [.. from x in new[] { 0, s, 2 * s } from y in new[] { 0, s } select (x, y)];
        var (share, pm) = PileLateral.Front(Grid(1.2), 0.4, 10, 0);
        Assert.Equal(P(0.8) / (2 * (P(0.8) + P(0.4) + P(0.3))), share, 9);
        Assert.Equal(0.8, pm, 9);
        Assert.Equal(1 / (2 * (1 + P(0.85) + P(0.7))), PileLateral.Front(Grid(2), 0.4, -10, 0).Share, 9);
        // Na outra direção são duas filas de três; longe umas das outras, partes iguais.
        Assert.Equal(P(0.8) / (3 * (P(0.8) + P(0.4))), PileLateral.Front(Grid(1.2), 0.4, 0, 10).Share, 9);
        Assert.Equal(1.0 / 6, PileLateral.Front(Grid(4), 0.4, 10, 0).Share, 9);
        // A 2 diâmetros: os de 3 vezes (2/3)^0,34 = 0,8712 na frente e (2/3)^0,38 = 0,8572 atrás (Kouretzis, 6.28, eq. 6.157 e 6.162).
        var near = PileLateral.Front([(0, 0), (0.8, 0)], 0.4, 10, 0);
        Assert.Equal(0.8 * 0.8712, near.Multiplier, 4);
        Assert.Equal(P(0.8 * 0.8712) / (P(0.8 * 0.8712) + P(0.4 * 0.8572)), near.Share, 4);
    }

    [Fact]
    public void HorizontalForceBendsThePiles()
    {
        var pile = Pile(PileType.Bored, 15, Log);
        FoundationLoad[] loads = [new("ELS", false, 700, Ha: 50), new("ELU", true, 980, Ha: 70)];
        var r = Check(Cap(pile), loads);
        // Argila com N > 2: nh = 0,8 MN/m³, C25; duas estacas a 3 diâmetros na direção da força: 0,8 na da frente e 0,4 na de trás.
        var (front, back) = (Math.Pow(0.8, 0.6), Math.Pow(0.4, 0.6));
        var t = Math.Pow(Reacao.Catalogs.Materials.Concrete.FromFck(25).SecantModulus * Math.PI * Math.Pow(0.4, 4) / 64 / (0.8 * 800), 0.2);
        Assert.Equal(0.93 * 70 * front / (front + back) * t, Value(r, "FLEXAO_ESTACA", "Md"), 6);
        Assert.InRange(Value(r, "FLEXAO_ESTACA", "As"), Value(r, "FUSTE_ESTACA", "As,c") + 0.1, Value(r, "FLEXAO_ESTACA", "As,máx"));
        Assert.DoesNotContain(r.Notes, n => n.Id == "DESLIZAMENTO");
        Assert.Contains("já está somado", r.Notes.Single(n => n.Id == "ARMADURA_FUSTE").Message);

        Assert.DoesNotContain(r.Notes, n => n.Id == "ESTACAS_PROXIMAS");
        Assert.Contains(Check(Cap(pile) with { Piles = [new(-0.5, 0), new(0.5, 0)] }, loads).Notes, n => n.Id == "ESTACAS_PROXIMAS");

        // Força que nem a taxa máxima leva reprova; a pré-moldada recebe o momento para a curva do fabricante; sem sondagem fica a nota antiga.
        Assert.True(Check(Cap(pile), loads[0], loads[1] with { Ha = 2000 }).Checks.Single(c => c.Id == "FLEXAO_ESTACA").Utilization > 1);
        Assert.Contains("curva do fabricante", Check(Cap(pile with { Type = PileType.Precast }), loads).Notes.Single(n => n.Id == "ESTACA_HORIZONTAL").Message);
        Assert.Contains(Check(Cap(null!), loads).Notes, n => n.Id == "DESLIZAMENTO");
    }

    [Fact]
    public void FileKeepsTheBoring()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.Foundations = [Cap(Pile(PileType.Franki, 9.5, Log))];
        var json = ModelFile.ToJson(m);
        var read = Assert.Single(ModelFile.FromJson(json).Foundations).Pile!;
        Assert.Equal((PileType.Franki, 9.5), (read.Type, read.Length));
        Assert.Equal(m.Foundations[0].Pile!.Spt, read.Spt);
        m.Foundations = [Cap(null!)];
        Assert.DoesNotContain("\"spt\"", ModelFile.ToJson(m));
    }
}
