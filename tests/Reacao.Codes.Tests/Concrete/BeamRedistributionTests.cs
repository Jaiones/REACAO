using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Redistribuição do momento negativo no pilar interno (NBR 6118:2023, 14.6.4.3), contra a conta à mão da viga contínua de dois
/// vãos iguais com carga uniforme: M = −q·ℓ²/8 no apoio, que cai para δ·M, e M(x) = q·x·(ℓ − x)/2 + M·x/ℓ no vão.
/// </summary>
public sealed class BeamRedistributionTests
{
    private const double L = 6, B = 0.20, H = 0.60;

    // Estações analíticas de cada barra: q, momentos nas pontas do vão, trecho [from, from + length] dele e sentido da barra.
    private sealed class Continuous(double q, Dictionary<int, (double From, double Length, bool Reversed, double M0, double M1)> bars) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            if (!bars.TryGetValue(memberId, out var bar))
                return [new(0, -100, 0, 0, 0, 0, 0), new(3, -100, 0, 0, 0, 0, 0)]; // pilares
            var (from, length, reversed, m0, m1) = bar;
            return Enumerable.Range(0, 25).Select(i =>
            {
                var x = length * i / 24;
                var s = from + (reversed ? length - x : x);
                var slope = q * (L / 2 - s) + (m1 - m0) / L;
                return new SectionForces(x, 0, 0, reversed ? -slope : slope, 0, q * s * (L - s) / 2 + m0 + (m1 - m0) * s / L, 0);
            }).ToList();
        }
    }

    private static (StructuralModel Model, IDesignForces Forces) TwoSpans(double q, double? delta, bool cantilever = false)
    {
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        var options = new Dictionary<string, string>();
        if (delta is { } value)
            options[ConcreteCriteriaKeys.Redistribution] = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        m.SetDesignCriterion(new DesignCriterion("Viga", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam }) { Options = options });
        var section = new RectangleSection(B, H).ToCoreSection();
        Node N(int id, double x) => m.AddNode(id, x, 0, 3);
        var (a, mid, b, half) = (N(1, 0), N(2, L), N(3, 2 * L), N(4, 1.5 * L));
        void Beam(int id, Node s, Node e) => m.AddMember(new Member(id, s, e, section, c30) { Design = new MemberDesign { Role = MemberRole.Beam }, Criterion = new CriterionLink("Viga") });
        // 2º vão em duas barras (nó de viga transversal no meio), a última lançada ao contrário.
        Beam(1, a, mid);
        Beam(2, mid, half);
        Beam(3, b, half);
        foreach (var n in cantilever ? [a, mid] : new[] { a, mid, b })
            m.AddMember(new Member(100 + n.Id, m.AddNode(100 + n.Id, n.X, 0, 0), n, new RectangleSection(0.3, 0.3).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        var support = -q * L * L / 8;
        return (m, new Continuous(q, new() { [1] = (0, L, false, 0, support), [2] = (0, L / 2, false, support, 0), [3] = (L / 2, L / 2, true, support, 0) }));
    }

    private static (double Support, double Span) Moments(ConcreteBeamDetail d) => (-d.Envelope.Min(p => p.MNegative), d.Envelope.Max(p => p.MPositive));

    [Fact]
    public void Support_moment_falls_to_delta_and_the_span_moment_keeps_the_equilibrium()
    {
        const double q = 30, delta = 0.8;
        var (model, forces) = TwoSpans(q, delta);
        var full = q * L * L / 8;
        var details = new[] { 1, 2, 3 }.ToDictionary(id => id, id => ConcreteMemberDesigner.DetailBeam(model, id, forces)!);
        Assert.Equal(delta * full, Moments(details[1]).Support, 6);
        Assert.Equal(delta * full, Moments(details[2]).Support, 6);
        // Máximo do vão com o apoio em δ·M: R²/(2q), R = q·ℓ/2 − δ·M/ℓ (as estações ficam a cada 25 cm).
        var r = q * L / 2 - delta * full / L;
        Assert.Equal(r * r / (2 * q), Moments(details[1]).Span, 0.01 * full);
        Assert.Equal(Moments(details[1]).Span, Math.Max(Moments(details[2]).Span, Moments(details[3]).Span), 0.01 * full);
        // Cortante no pilar: q·ℓ/2 + δ·M/ℓ, dos dois lados; na barra invertida o equilíbrio é o mesmo.
        Assert.Equal(q * L / 2 + delta * full / L, details[1].Envelope.Max(p => Math.Abs(p.V)), 6);
        Assert.Equal(q * L / 2 + delta * full / L, details[2].Envelope.Max(p => Math.Abs(p.V)), 6);
        Assert.Equal(r, details[3].Envelope.Max(p => Math.Abs(p.V)), 6);

        var checks = new ConcreteMemberDesigner().Check(model, forces).Where(x => x.MemberId <= 3).ToList();
        Assert.All(checks, x => Assert.Contains(x.Notes, n => n.Id == "MOMENTO_REDISTRIBUIDO" && n.Message.Contains("0,90")));
    }

    [Fact]
    public void Nothing_changes_without_the_option_nor_beside_a_cantilever_and_the_neutral_axis_limits_delta()
    {
        const double q = 30;
        var full = q * L * L / 8;
        foreach (var (model, forces) in new[] { TwoSpans(q, null), TwoSpans(q, 1), TwoSpans(q, 0.8, cantilever: true) })
        {
            Assert.Equal(full, Moments(ConcreteMemberDesigner.DetailBeam(model, 1, forces)!).Support, 6);
            Assert.DoesNotContain(new ConcreteMemberDesigner().Check(model, forces), x => x.Notes.Any(n => n.Id == "MOMENTO_REDISTRIBUIDO"));
        }

        // Viga muito solicitada: x/d pede δ maior que 0,75, e a seção do apoio cumpre x/d ≤ (δ − 0,44)/1,25.
        var (heavy, loads) = TwoSpans(64, 0.75);
        var d = ConcreteMemberDesigner.DetailBeam(heavy, 1, loads)!;
        var delta = Moments(d).Support / (64 * L * L / 8);
        Assert.InRange(delta, 0.76, 0.99);
        var concrete = new ConcreteDesignParameters(30);
        var depth = H - d.Cover - 0.015;
        var flex = Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.Design(B, H, depth, H - depth, Moments(d).Support, concrete);
        Assert.True(flex.X / depth <= (delta - 0.44) / 1.25 + 1e-6, $"x/d {flex.X / depth:0.000}, δ {delta:0.00}");
    }
}
