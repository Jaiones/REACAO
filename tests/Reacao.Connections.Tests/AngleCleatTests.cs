using System.Numerics;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Diagonal de tubo na cantoneira de apoio ("Tube angle bracing" do Revit 2026, capturas de 25/12).</summary>
public class AngleCleatTests
{
    private static readonly CleatLayout K = new(2, 0.016, 0.050, 0.035, 0.045, 0.075);

    private static double Force(CalcStep root, string title) => root.All().First(x => x.Title.StartsWith(title, StringComparison.Ordinal)) is var s
        ? s.Verdict!.Utilization * s.Value : double.NaN;

    /// <summary>
    /// Conta fechada: N = 40 kN de tração a 45° da face, aba de 8 mm, 2 parafusos de 16 mm a 50 mm, g = 45 mm.
    /// N_⊥ = N_∥ = 40·cos 45° = 28,28 kN; e = 45 − 4 = 41 mm; Σx² = 2·0,025² = 1,25e−3 m²;
    /// corte = √((28,28/2)² + (28,28·0,041·0,025/1,25e−3)²) = √(14,14² + 23,19²) = 27,16 kN; tração 14,14 kN por parafuso.
    /// </summary>
    [Fact]
    public void Parafusos_da_cantoneira_em_conta_fechada()
    {
        var c = Math.Cos(Math.PI / 4);
        var r = BracingDesign.CheckCleat(K, 0.008, "MR 250", (0.0125, 0.040, 0.050), 40, 0, c);
        Assert.Equal(27.16, Force(r, "Parafuso da cantoneira no apoio, corte"), 2);
        Assert.Equal(14.14, Force(r, "Parafuso da cantoneira no apoio, tração"), 2);
        Assert.Equal(28.28, Force(r, "Aba da cantoneira no apoio ao cisalhamento"), 2);
        Assert.Contains(r.All(), x => x.Title == "Efeito alavanca na parede do apoio");
        Assert.DoesNotContain(r.All(), x => x.Id.EndsWith(".aviso", StringComparison.Ordinal));

        // Compressão encosta a aba na face: nenhum parafuso tracionado, e a parede sem borda não fica pendente.
        var pushed = BracingDesign.CheckCleat(K, 0.008, "MR 250", null, 0, 40, c);
        Assert.DoesNotContain(pushed.All(), x => x.Title.Contains("tração", StringComparison.Ordinal) || x.Id.EndsWith(".aviso", StringComparison.Ordinal));
        // Tração com os parafusos numa parede sem borda: pendente.
        Assert.Contains(BracingDesign.CheckCleat(K, 0.008, "MR 250", null, 40, 0, c).All(), x => x.Id.EndsWith(".cantoneira.parede.aviso", StringComparison.Ordinal));
    }

    /// <summary>
    /// Tubo Ø 88,9 chegando ao pilar CS 300 x 62: a cantoneira encosta na face do pilar, sem cruzar peça, e a ligação lida
    /// de volta tem a mesma cantoneira e a verificação com os passos dela.
    /// </summary>
    [Fact]
    public void Tubo_na_cantoneira_do_pilar()
    {
        var tube = ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "Tubo Ø 88,90 x 4,75").ToCoreSection();
        var model = BracingDesignTests.Frame(tube);
        var l = BracingDesign.Ladder(BracingDesign.Section(model.Members.First(m => m.Id == 3))!, false).First(x => !x.Sandwich);
        var cleat = BracingDesign.CleatDefault(l);
        var c = BracingTemplates.AngleCleat(model, 1, 1, 3, 1, l, cleat);
        model.Connections = [c];

        var read = BracingTemplates.ReadCleat(c)!.Value;
        Assert.Equal(cleat.Bolts, read.Layout.Bolts);
        Assert.Equal(cleat.Pitch, read.Layout.Pitch, 9);
        Assert.Equal(cleat.Gauge, read.Layout.Gauge, 9);
        Assert.Equal(cleat.Leg, read.Layout.Leg, 9);
        Assert.Equal(l.Bolts, Assert.Single(BracingTemplates.ReadAll(model, c)).Layout.Bolts);
        Assert.Null(BracingTemplates.LegBoltsOf(c));

        // Aba no apoio: toda do lado da diagonal (x ≥ 0) e encostada na face do pilar.
        var leg = ConnectionGeometry.Plates(model, c).First(p => p.Part == 3).Faces.SelectMany(f => f).ToList();
        var face = leg.Min(v => v.X);
        Assert.True(face > 0.004 && leg.Max(v => v.X) - face <= 0.008 + 1e-6, $"{face} {leg.Max(v => v.X)}");
        Assert.Empty(ConnectionInterference.Find(model));

        // Com 60 kN a aba de 8 mm já não basta ao efeito alavanca (1,01); com 40 kN tudo atende, mesa do pilar incluída.
        var result = Assert.Single(ConnectionChecks.Run(model, new Pull(40)));
        Assert.Null(result.Problem);
        Assert.True(result.Trail!.Verdict!.Ok);
        Assert.Contains(result.Trail!.All(), x => x.Title == "Efeito alavanca na parede do apoio");
        Assert.False(Assert.Single(ConnectionChecks.Run(model, new Pull(60))).Trail!.Verdict!.Ok);
        Assert.Contains(result.Trail!.All(), x => x.Title == "Cantoneira de apoio na face do apoio");
        Assert.DoesNotContain(result.Trail!.All(), x => x.Title.StartsWith("Solda da cartela no apoio", StringComparison.Ordinal));
        Assert.Equal("Tube angle bracing", RevitConnections.Map(model, c).RevitType);
    }

    private sealed class Pull(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, memberId == 3 ? n : 0, 0, 0, 0, 0, 0), new SectionForces(1, memberId == 3 ? n : 0, 0, 0, 0, 0, 0)];
    }
}
