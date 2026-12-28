using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Detailing;
using ColumnDetailing = Reacao.Codes.Concrete.Detailing.ColumnDetailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Pilar circular (pedido da lista da v1.0): seção de 40 cm de diâmetro em C30, contas à mão pela ABNT NBR 6118:2023.
/// Compressão centrada com εc2 (8.2.10.1 e 17.2.2), raio de giração D/4 na esbeltez (15.8.2) e As,mín de 17.3.5.3.1.
/// </summary>
public class CircularColumnTests
{
    private static readonly ConcreteDesignParameters C30 = new(30);

    private static ReinforcingBar[] Bars(double r, double area) =>
        [.. Enumerable.Range(0, 8).Select(i => new ReinforcingBar(r * Math.Cos(i * Math.PI / 4), r * Math.Sin(i * Math.PI / 4), area))];

    [Fact]
    public void Centered_compression_and_symmetry()
    {
        // 0,85·fcd·πD²/4 + As·Es·εc2 = 0,85·21 428,6·0,125 664 + 16e-4·420 000 = 2 288,9 + 672 = 2 960,9 kN.
        var section = RectangularColumnSection.Circular(0.40, Bars(0.15, 2e-4), C30);
        Assert.Equal(0.85 * 30_000 / 1.4 * Math.PI * 0.16 / 4 + 16e-4 * 420_000, section.MaxCompression, 1);

        // 8 barras a 45°: a resistência em θ = 0 e em θ = 45° tem o mesmo módulo.
        var a = section.Resistance(1000, 0)!.Value;
        var b = section.Resistance(1000, Math.PI / 4)!.Value;
        Assert.Equal(Math.Sqrt(a.Mx * a.Mx + a.My * a.My), Math.Sqrt(b.Mx * b.Mx + b.My * b.My), 0);
    }

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    [Fact]
    public void Designer_checks_circular_column_with_circle_area_and_slenderness()
    {
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 0, 0, 3);
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), new CircleSection(0.40).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Column } });
        var forces = new Forces([new SectionForces(0, -1000, 0, 0, 0, 0, 0), new SectionForces(3, -1000, 0, 0, 0, 0, 0)]);

        var check = new ConcreteMemberDesigner().Check(model, forces).Single().Checks.Single();
        double S(string name) => check.Trail.Symbols.Single(s => s.Name == name).Value;
        // λ = 4·ℓe/D = 4·3/0,4 = 30 (retângulo equivalente daria 26).
        Assert.Equal(30, S("λy"), 9);
        // As,máx = 4 % de πD²/4 = 50,27 cm²; As,mín = máx(0,15·Nd/fyd; 0,4 % Ac) = máx(3,45; 5,03) = 5,03 cm².
        Assert.Equal(0.04 * Math.PI * 0.16 / 4 * 1e4, S("As,máx"), 6);
        Assert.Equal(0.004 * Math.PI * 0.16 / 4 * 1e4, S("As"), 6);
        Assert.True(check.Ok);

        // A torção do pilar circular não é verificada, e isso fica como pendência.
        var twisted = new ConcreteMemberDesigner().Check(model, new Forces([new(0, -1000, 0, 0, 30, 0, 0), new(3, -1000, 0, 0, 30, 0, 0)])).Single();
        Assert.Contains(twisted.Notes, n => n.Id == "TORCAO_PILAR_NAO_VERIFICADA" && PendingChecks.IsPending(n));
    }

    private static StructuralModel Column(double d, double length)
    {
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 0, 0, length);
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), new CircleSection(d).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Column } });
        return model;
    }

    private sealed class TwoCombinations(SectionForces[] ultimate, SectionForces[] quasiPermanent) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("QP", false)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "ELU" ? ultimate : quasiPermanent;
    }

    [Fact]
    public void Slender_circle_uses_diagram_with_creep_of_circle()
    {
        // D = 30 cm, ℓ = 7 m: λ = 4·7/0,30 = 93,3 > 90 → M, N, 1/r com fluência (15.8.4).
        // Ic = πD⁴/64; 2Ac/u = D/2 = 15 cm na Tabela 8.1 (70 %, 30 dias).
        var model = Column(0.30, 7);
        model.AddCombination(new LoadCombination("QP", []) { Kind = CombinationKind.ServiceQuasiPermanent });
        var forces = new TwoCombinations([new(0, -500, 0, 0, 0, 30, 0), new(7, -500, 0, 0, 0, 30, 0)],
            [new(0, -300, 0, 0, 0, 8, 0), new(7, -300, 0, 0, 0, 8, 0)]);
        var k = new ConcreteMemberDesigner().Check(model, forces).Single().Checks.Single();
        Assert.True(double.IsFinite(k.Utilization));
        var phi = ConcreteCreep.Coefficient(30, 70, 15, 30);
        var eci = Reacao.Catalogs.Materials.Concrete.FromFck(30).InitialTangentModulus;
        var ea = 7 / (200 * Math.Sqrt(7));
        Assert.Equal(phi, k.Trail.Symbols.Single(x => x.Name == "φ").Value, 9);
        Assert.Equal(ColumnSecondOrder.CreepEccentricity(8, 300, ea, phi, eci, Math.PI * Math.Pow(0.30, 4) / 64, 7),
            k.Trail.Symbols.Single(x => x.Name == "ecc,y").Value, 9);
        Assert.Equal(0.30 / 4, RectangularColumnSection.Circular(0.30, Bars(0.1, 1e-4), C30).Gyration, 12);
    }

    [Fact]
    public void Circular_detailing_checks_and_schedule()
    {
        // Pilar Ø 40, 3 m, N = 1000 kN: As = 5,03 cm² (0,4 % de πD²/4) → 8 φ 10 (6,28 cm²) automáticas.
        var model = Column(0.40, 3);
        var forces = new Forces([new SectionForces(0, -1000, 0, 0, 0, 0, 0), new SectionForces(3, -1000, 0, 0, 0, 0, 0)]);
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, forces)!;
        Assert.True(detail.Circle);
        Assert.Equal((8, 0.010), (detail.Bars.Count, detail.Bars.Diameter));
        Assert.True(detail.Ok, string.Join(", ", detail.Checks.Where(c => !c.Ok).Select(c => c.Id)));

        // 5 barras: menos que 6 na seção circular (18.4.2.2).
        var five = ColumnDetailing.CheckCircular(0.40, 0.03, 0, new AdoptedBars(5, 0.016), new AdoptedStirrups(0.005, 0.15), 0.019);
        Assert.False(five.Single(c => c.Id == "BARRAS_CIRCULAR").Ok);

        // Barras no raio D/2 − (c + φt + φ/2) = 0,2 − 0,04 = 0,16 m.
        var p = ColumnDetailing.CircularPositions(0.40, 0.03, 0.005, 0.010, 8);
        Assert.All(p, q => Assert.Equal(0.16, Math.Sqrt(Math.Pow(q.Y - 0.2, 2) + Math.Pow(q.Z - 0.2, 2)), 9));

        // Estribo circular: π·(D − 2c − φt) + 2·máx(5φt, 5 cm) = π·0,335 + 0,10.
        var marks = ColumnDetailing.Schedule(3, 0.40, 0.40, 0.03, new AdoptedBars(8, 0.010), new AdoptedStirrups(0.005, 0.12), circle: true);
        Assert.Equal(Math.PI * 0.335 + 0.10, marks[1].Length, 9);
        Assert.Equal(25, marks[1].Quantity); // ⌊3/0,12⌋, o primeiro a s/2 do pé
    }
}
