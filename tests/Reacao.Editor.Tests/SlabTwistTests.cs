using Reacao.Codes.Concrete;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Fator da rigidez à torção da laje (formato 55, ADR 0278): arquivo, cálculo e janela do concreto.</summary>
public sealed class SlabTwistTests
{
    private const double A = 6, B = 5, H = 0.12, E = 26.8e6, Q = 10, Nu = 0.2;
    private static readonly Material C30 = new("C30", E, 25, E / (2 * (1 + Nu))) { Kind = MaterialKind.CastInPlaceConcrete };

    private static StructuralModel Slab(double twist)
    {
        var m = new StructuralModel();
        const int n = 20;
        for (var (i, id) = (0, 1); i <= n; i++)
            for (var j = 0; j <= n; j++)
                if (i is 0 or n || j is 0 or n)
                    m.AddSupport(new Support(m.AddNode(id++, A * i / n, B * j / n, 0), [i == 0 && j == 0, j == 0 && i is 0 or n, true, false, false, false]));
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(A, 0, 0), new(A, B, 0), new(0, B, 0)], H, C30, A / n) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0), TwistFactor = twist });
        var post = m.AddNode(9000, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(1, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));
        m.AddCombination(new LoadCombination("QP", [(q, 0.3)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(q, 0.4)]) { Kind = CombinationKind.ServiceFrequent });
        return m;
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.6)]
    [InlineData(0.25)]
    public void Simply_supported_plate_follows_the_orthotropic_series(double twist)
    {
        // Placa ortótropa apoiada nas quatro bordas (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2. ed., 1959,
        // art. 85): w = Σ 16·q/(π⁶·m·n)·sen·sen/(D·m⁴/a⁴ + 2·H·m²n²/(a²b²) + D·n⁴/b⁴), com H = ν·D + t·(1 − ν)·D e t o fator.
        var d = E * H * H * H / 12 / (1 - Nu * Nu);
        var h = Nu * d + twist * (1 - Nu) * d;
        var (w, mx) = (0.0, 0.0);
        for (var i = 1; i < 60; i += 2)
            for (var j = 1; j < 60; j += 2)
            {
                var (p, r) = (i * Math.PI / A, j * Math.PI / B);
                var term = 16 * Q / (Math.PI * Math.PI * i * j) / (d * Math.Pow(p, 4) + 2 * h * p * p * r * r + d * Math.Pow(r, 4))
                    * Math.Sin(i * Math.PI / 2) * Math.Sin(j * Math.PI / 2);
                w += term;
                mx += d * (r * r + Nu * p * p) * term;
            }

        var m = Slab(twist);
        var set = SlabChecksTests.Run(m);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
        var state = set.States.Single(s => s.Name == "Q").State!;
        Assert.Equal(w, set.Model!.Nodes.Max(n => Math.Abs(state.Displacement(n.Id).Uz)), 0.02 * w);
        // O maior momento das cascas na direção do vão menor (o arquivo e a verificação usam o mesmo).
        Assert.Equal(mx, set.Model.Shells.Max(s => Math.Abs(state.Shell(s.Id).My)), 0.03 * mx);
        // Sem fissurar (0,3·q): a flecha é a elástica vezes 1 + αf.
        var row = Assert.Single(SlabChecks.Serviceability(m, set));
        Assert.Equal(1, row.StiffnessFactor, 9);
        Assert.Equal(0.3 * w * (1 + BeamDeflection(1)), row.Deflection, 0.02 * row.Deflection);
        var memorial = Reacao.Editor.Reports.ProjectMemorial.Build(m, set, Reacao.Codes.Memorial.ApostilaLevel.Technical);
        Assert.Equal(twist < 1, memorial.Chapters.SelectMany(c => c.Paragraphs).Any(x => x.Contains("torção reduzida no cálculo")));
        static double BeamDeflection(double t0) => Reacao.Codes.Concrete.Beams.BeamDeflection.CreepFactor(t0);
    }

    [Fact]
    public void Factor_goes_to_the_file_only_when_reduced_and_is_validated()
    {
        var json = ModelFile.ToJson(Slab(0.6));
        Assert.Contains("\"twistFactor\": 0.6", json);
        Assert.Equal(0.6, ModelFile.FromJson(json).Plates.Single().TwistFactor);
        Assert.DoesNotContain("twistFactor", ModelFile.ToJson(Slab(1)));
        Assert.Contains("torção", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"twistFactor\": 0.6", "\"twistFactor\": 1.5"))).Message);
        Assert.Contains(Slab(1).Plates.Single() with { TwistFactor = 0 } is var p ? p.Validate() : [], e => e.Contains("torção"));
    }

    [Fact]
    public void Window_factor_reaches_all_concrete_slabs_and_the_new_ones()
    {
        var d = ModelBridge.FromModel(Slab(1));
        Assert.Equal(1, ConcreteSettingsEdits.SlabTwist(d));
        var reduced = ConcreteSettingsEdits.SetSlabTwist(0.6).Apply(d);
        Assert.Equal(0.6, reduced.Plates[1].TwistFactor);
        var added = reduced with { Plates = reduced.Plates.Add(2, reduced.Plates[1] with { Id = 2, TwistFactor = 1 }) };
        Assert.Equal(0.6, ConcreteSettingsEdits.WithDefaultNonlinearity(reduced, added, [], [2]).Plates[2].TwistFactor);
        Assert.Same(reduced, ConcreteSettingsEdits.SetSlabTwist(0.6).Apply(reduced));
    }
}
