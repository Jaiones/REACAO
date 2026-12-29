using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Cortante fora da flexão simples, da verificação aos estribos, por contas fechadas da ABNT NBR 6118:2023: Vc = 0 na seção toda
/// tracionada (17.4.2.2 b), mínima do pilar (17.4.1.1.1 e 17.4.1.1.2 c) e ligação mesa–alma (18.3.7).
/// </summary>
public sealed class TensionShearTests
{
    private const double Fywd = 435_000;
    private static readonly ConcreteDesignParameters C30 = new(30);

    private sealed class Forces(params SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static StructuralModel Model(MemberRole role, string? tee = null)
    {
        var m = new StructuralModel();
        var column = role == MemberRole.Column;
        m.AddNode(1, 0, 0, 0); m.AddNode(2, column ? 0 : 5, 0, column ? 3 : 0);
        var section = tee is not null && Reacao.Catalogs.Profiles.ConcreteSections.TryParse(tee, out var p) ? p!.ToCoreSection() : new RectangleSection(0.20, 0.50).ToCoreSection();
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = role } });
        return m;
    }

    private static MemberCheck Shear(StructuralModel m, IDesignForces f) => new ConcreteMemberDesigner().Check(m, f).Single().Checks.First(c => c.Id == "CORTANTE");

    private static double Value(MemberCheck c, string name) => c.Trail.Symbols.Single(s => s.Name == name).Value;

    // Cortante que vai de +v a −v, momento −m no vão todo e normal n.
    private static Forces Beam(double n, double v, double m = 0) =>
        new([.. Enumerable.Range(0, 11).Select(i => new SectionForces(i * 0.5, n, 0, v * (1 - i / 5.0), 0, m, 0))]);

    [Fact]
    public void Beam_fully_in_tension_loses_Vc_from_the_check_to_the_stirrups()
    {
        var model = Model(MemberRole.Beam);
        var plain = Shear(model, Beam(0, 70));
        Assert.True(Value(plain, "Vc") > 70);
        Assert.Equal(0, Value(plain, "Asw,calc/s"));

        // 400 kN em 20 × 50: 4 MPa, a seção fissura inteira, e os estribos levam os 70 kN sozinhos.
        var forces = Beam(400, 70);
        var pulled = Shear(model, forces);
        var d = Value(new ConcreteMemberDesigner().Check(model, forces).Single().Checks.Single(c => c.Id == "FLEXAO"), "d");
        Assert.Equal(70 / (0.9 * d * Fywd) * 1e4, Value(pulled, "Asw,calc/s"), 6);
        Assert.Equal(70, Value(pulled, "VSd,t"), 9);

        // Com 170 kN, os estribos desenhados cobrem a cortante inteira em cada faixa.
        forces = Beam(400, 170);
        var detail = ConcreteMemberDesigner.DetailBeam(model, 1, forces)!;
        Assert.True(detail.Result.Checks.Single(c => c.Id == "ESTRIBOS").Ok);
        Assert.True(detail.Stirrups.AreaPerLength * 0.9 * d * Fywd >= 170 * 0.98);
        var area = detail.Stirrups.AreaPerLength * detail.Stirrups.Spacing;
        foreach (var (from, to, spacing) in ConcreteMemberDesigner.StirrupBands(detail, 5, C30))
            foreach (var p in detail.Envelope.Where(p => p.X >= from && p.X <= to))
                Assert.True(area / spacing * 0.9 * d * Fywd >= p.V * 0.98, $"x = {p.X}: c/ {spacing}");
    }

    [Theory]
    [InlineData(20, 0)] // 0,2 MPa: não fissura
    [InlineData(100, 60)] // o momento comprime uma face: 60 > 100·(d − h/2)
    public void Small_tension_or_large_moment_keeps_Vc(double n, double m) =>
        Assert.Equal(Value(Shear(Model(MemberRole.Beam), Beam(0, 70, m)), "Asw,calc/s"), Value(Shear(Model(MemberRole.Beam), Beam(n, 70, m)), "Asw,calc/s"), 9);

    [Fact]
    public void Column_ties_carry_the_shear()
    {
        var model = Model(MemberRole.Column);
        ConcreteColumnDetail Detail(IDesignForces f) => ConcreteMemberDesigner.DetailColumn(model, 1, f)!;
        static double Leg(AdoptedStirrups t) => Math.PI * t.Diameter * t.Diameter / 4 / t.Spacing;

        // Pouco momento, sem fissura e VSd ≤ Vc: só os estribos de 18.4.3.
        var light = new Forces(new(0, -800, 0, 5, 0, -5, 0), new(3, -800, 0, 5, 0, 10, 0));
        Assert.Equal(0, Value(Shear(model, light), "Asw/s"));
        Assert.DoesNotContain(Detail(light).Checks, c => c.Id == "ESTRIBO_CORTANTE");

        // Cortante alta: antes os estribos automáticos saíam os mesmos, e a verificação só mostrava Asw/s.
        var heavy = new Forces(new(0, -300, 0, 220, 0, -100, 0), new(3, -300, 0, 220, 0, 100, 0));
        var asw = Value(Shear(model, heavy), "Asw/s") * 1e-4;
        Assert.True(asw > 2 * Leg(Detail(light).Stirrups));
        Assert.True(Leg(Detail(heavy).Stirrups) >= asw / 2 - 1e-12);
        Assert.True(Detail(heavy).Checks.Single(c => c.Id == "ESTRIBO_CORTANTE").Ok);

        // Fissurado com VSd ≤ Vc: a mínima de 17.4.1.1.1. Tracionado: a treliça leva tudo.
        var bent = new Forces(new(0, -100, 0, 40, 0, -60, 0), new(3, -100, 0, 40, 0, 60, 0));
        Assert.Equal(0.2 * C30.Fctm / 500_000 * 0.20 * 1e4, Value(Shear(model, bent), "Asw/s"), 9);
        var tie = Shear(model, new Forces(new(0, 400, 0, 70, 0, 0, 0), new(3, 400, 0, 70, 0, 0, 0)));
        Assert.Equal(70 / (0.9 * Value(tie, "d") * Fywd) * 1e4, Value(tie, "Asw/s"), 6);
    }

    [Theory]
    [InlineData("T 20x60 mesa 80x12", 0.375)]
    [InlineData("L 20x60 mesa 80x12", 0.75)]
    public void Flange_interface_balances_the_flange_force(string name, double share)
    {
        // Viga biapoiada com q: a força que a mesa recebe entre o apoio (onde vSd é a maior) e o meio, vSd·(ℓ/2)/2, é a parte da
        // aba em Md/(0,9·d) (Wight e MacGregor, 2012, exemplo 17-14, com o mesmo equilíbrio).
        const double Q = 60, L = 5;
        var model = Model(MemberRole.Beam, name);
        var forces = new Forces([.. Enumerable.Range(0, 11).Select(i => i * L / 10).Select(x => new SectionForces(x, 0, 0, Q * (L / 2 - x), 0, Q * x * (L - x) / 2, 0))]);
        var r = new ConcreteMemberDesigner().Check(model, forces).Single();
        var k = r.Checks.Single(c => c.Id == "LIGACAO_MESA_ALMA");
        Assert.Equal(share * Q * L * L / 8 / (0.9 * Value(k, "d")), Value(k, "vSd") * L / 4, 6);
        Assert.Equal(Value(k, "vSd") / (500_000 / 1.15) * 1e4, Value(k, "Asf/s"), 6);
        Assert.Equal(0.27 * (1 - 30 / 250.0) * C30.Fcd * 0.12, Value(k, "vRd2"), 6);
        Assert.Contains(r.Notes, n => n.Id == "LIGACAO_MESA_ALMA");

        // Pouca carga: a mínima de 1,5 cm²/m.
        var small = new ConcreteMemberDesigner().Check(model, Beam(0, 5, 1)).Single().Checks.Single(c => c.Id == "LIGACAO_MESA_ALMA");
        Assert.Equal(1.5, Value(small, "Asf/s"), 9);
    }
}
