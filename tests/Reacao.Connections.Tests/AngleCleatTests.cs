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

/// <summary>Barra chata com parafuso de tração ("Flat bracing with tension bolt" do Revit 2026, capturas de 25/12).</summary>
public class TensionBoltTests
{
    private static CalcStep Step(CalcStep root, string title) => root.All().First(x => x.Title.StartsWith(title, StringComparison.Ordinal));

    /// <summary>
    /// Conta fechada, chata 50,8 × 6,35 com 30 kN e as medidas (d = 16, furo-padrão de 18 mm, U de 19 mm com h = 48 mm,
    /// batente de 16 mm e 88,8 mm, A36: f_y = 250 MPa, γ_a1 = 1,10): e = 24 + 2 = 26 mm; batente M = 30·0,026 = 0,78 kN·m contra
    /// (0,0888 − 0,018)·0,016²/4·250e3/1,10 = 1,0298 kN·m; fundo do U M = 30·(0,0508 + 0,019)/4 = 0,5235 kN·m contra
    /// (0,048 − 0,018)·0,019²/4·250e3/1,10 = 0,6153 kN·m; cordão do batente √(15² + (0,78/0,016)²) = 51,006 kN.
    /// </summary>
    [Fact]
    public void Parafuso_de_tracao_em_conta_fechada()
    {
        var k = TensionBoltDesign.Default(0.0508) with { Stop = 0.016, StopWidth = 0.0888, Bracket = 0.019 };
        var r = TensionBoltDesign.Check(k, 0.0508, 0.00635, 0.15, "ASTM A36", 30, 0);
        double Force(string title) => Step(r, title).Verdict!.Utilization * Step(r, title).Value;
        Assert.Equal(0.026, k.Arm, 9);
        Assert.Equal(1.0298, Step(r, "Batente à flexão").Value, 4);
        Assert.Equal(0.78, Force("Batente à flexão"), 4);
        Assert.Equal(0.6153, Step(r, "Fundo do U à flexão").Value, 4);
        Assert.Equal(0.5235, Force("Fundo do U à flexão"), 4);
        Assert.Equal(51.006, Force("Solda do batente na cartela"), 3);
        Assert.True(r.Verdict!.Ok);
        Assert.Contains(TensionBoltDesign.Check(k, 0.0508, 0.00635, 0.15, "ASTM A36", 30, 5).All(), x => x.Title == "Compressão na barra de tração" && x.Verdict is { Ok: false });
    }

    /// <summary>Chata no pilar CS 300 x 62: as peças não se cruzam, a leitura devolve as medidas e o tipo do Revit é o da captura.</summary>
    [Fact]
    public void Chata_com_parafuso_de_tracao_no_pilar()
    {
        var flat = ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == "Chata 50,80 x 6,35").ToCoreSection();
        var model = BracingDesignTests.Frame(flat);
        var k = TensionBoltDesign.Default(0.0508);
        var c = BracingTemplates.TensionBolt(model, 1, 1, 3, 1, k);
        model.Connections = [c];
        var read = BracingTemplates.ReadTensionBolt(model, c)!.Value;
        Assert.Equal(k, read.Layout with { Gap = k.Gap });
        Assert.Equal(k.Gap, read.Layout.Gap, 9);
        Assert.Empty(ConnectionInterference.Find(model));
        var result = Assert.Single(ConnectionChecks.Run(model, new Pull(20)));
        Assert.Null(result.Problem);
        Assert.True(result.Trail!.Verdict!.Ok, string.Join(" | ", result.Trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => x.Title)));
        Assert.Equal("Flat bracing with tension bolt", RevitConnections.Map(model, c).RevitType);
    }

    private sealed class Pull(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, memberId == 3 ? n : 0, 0, 0, 0, 0, 0), new SectionForces(1, memberId == 3 ? n : 0, 0, 0, 0, 0, 0)];
    }
}

/// <summary>Diagonal I emendada na cartela com cantoneiras nas mesas ("Bracing I splice angle single" do Revit 2026).</summary>
public class IAngleSpliceTests
{
    private static readonly Section W200 = new("W 200 x 26,6", 0.00341, 1e-6, 1e-6, 1e-8)
        { Profile = new CatalogReference(ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Designation == "W 200 x 26,6")).Name, "W 200 x 26,6") };

    /// <summary>
    /// Conta fechada da repartição: I com A = 16,6 cm², d = 148, t_f = 4,9 e t_w = 4,3 mm (o mesmo do teste da emenda sem
    /// cantoneiras): A_w = (0,148 − 2·0,0049)·0,0043 = 5,943 cm²; cada mesa leva 200·(16,6 − 5,943)/2/16,6 = 64,20 kN e a alma
    /// 200·5,943/16,6 = 71,60 kN, 35,80 kN por parafuso em corte duplo; o I fica com C_t = 1 e os furos das mesas:
    /// A_n = 16,6e−4 − 0,020·0,0043 − 2·0,020·0,0049 = 13,78e−4 m², ruptura 13,78e−4·400e3/1,35 = 408,3 kN (o escoamento, 377,3, governa).
    /// </summary>
    [Fact]
    public void Reparticao_entre_alma_e_cantoneiras()
    {
        var fl = 0.1 * 0.0049;
        var web = (0.148 - 2 * 0.0049) * 0.0043 / 2;
        var s = new BraceSection(BraceShape.ISection, 16.6e-4, 0.148, 0.0043, (fl * 0.025 + web * 0.0043 / 4) / (fl + web), 0.100, 0.0049);
        var l = new BraceLayout(2, 0.016, 0.050, 0.035, 0.0095, 0, 0, 0.008, 0.0095, true);
        var g = new BraceGeometry(0.1, 0.135, 0.22, 0.235, 0.3, 0.06, 0.3, 0.08);
        var fa = new FlangeAngleLayout(0.040, 0.00635, 2, 0.050, 0.035, 0.022);
        var trail = BracingDesign.Check(s, l, g, "MR 250", 200, 0, angles: fa);
        Assert.Equal(64.20, trail.All().Single(x => x.Title == "Força em cada cantoneira").Value, 2);
        var shear = trail.All().Single(x => x.Title == "Parafuso, corte duplo");
        Assert.Equal(35.80, shear.Verdict!.Utilization * shear.Value, 2);
        var angle = trail.All().Single(x => x.Title == "Parafuso da cantoneira, corte simples");
        Assert.Equal(32.10, angle.Verdict!.Utilization * angle.Value, 2);
        Assert.Equal(377.3, trail.All().Single(x => x.Title == "Diagonal à tração").Value, 1);
    }

    /// <summary>W 200 x 26,6 no pilar CS 300 x 62: as peças não se cruzam, a leitura devolve as cantoneiras, atende e vira o tipo do Revit.</summary>
    [Fact]
    public void Diagonal_I_com_cantoneiras_no_pilar()
    {
        var model = BracingDesignTests.Frame(W200, new MemberDesign { Role = MemberRole.Brace });
        var s = BracingDesign.Section(model.Members.First(m => m.Id == 3))!;
        var l = BracingDesign.Ladder(s, false).First();
        var fa = BracingDesign.FlangeAngleDefault(s, l)!;
        var c = BracingTemplates.IAngleSplice(model, 1, 1, 3, 1, l, fa);
        model.Connections = [c];
        Assert.Equal(fa, Assert.Single(BracingTemplates.ReadAll(model, c)).FlangeAngles);
        Assert.Empty(ConnectionInterference.Find(model));
        var result = Assert.Single(ConnectionChecks.Run(model, new Pull(150)));
        Assert.Null(result.Problem);
        Assert.True(result.Trail!.Verdict!.Ok, string.Join(" | ", result.Trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => x.Title)));
        Assert.Contains(result.Trail.All(), x => x.Title == "Cantoneira à tração");
        Assert.Equal("Bracing I splice angle single", RevitConnections.Map(model, c).RevitType);
    }

    private sealed class Pull(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, memberId == 3 ? n : 0, 0, 0, 0, 0, 0), new SectionForces(1, memberId == 3 ? n : 0, 0, 0, 0, 0, 0)];
    }
}

/// <summary>Diagonal I no toco soldado no apoio, com emenda de talas ("I bracing splice full gusset simple" do Revit 2026).</summary>
public class IStubTests
{
    private static readonly Section W200 = new("W 200 x 26,6", 0.00341, 1e-6, 1e-6, 1e-8)
        { Profile = new CatalogReference(ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Designation == "W 200 x 26,6")).Name, "W 200 x 26,6") };

    /// <summary>
    /// W 200 x 26,6 no pilar CS 300 x 62 com 150 kN: o toco e as talas não cruzam outras peças, a leitura devolve as medidas e a
    /// emenda é a da viga (Pfeil 9.4.2) com N só: tala da mesa com N·A_f/A; a solda do toco no contorno leva N.
    /// </summary>
    [Fact]
    public void Toco_emendado_no_pilar()
    {
        var model = BracingDesignTests.Frame(W200, new MemberDesign { Role = MemberRole.Brace });
        var k = BracingTemplates.IStubDefault(model, 3);
        var c = BracingTemplates.IStub(model, 1, 1, 3, 1, k);
        model.Connections = [c];
        var read = BracingTemplates.ReadIStub(model, c)!.Value;
        Assert.Equal(k, read.Layout);
        Assert.Empty(ConnectionInterference.Find(model));
        var result = Assert.Single(ConnectionChecks.Run(model, new Pull(150)));
        Assert.Null(result.Problem);
        Assert.True(result.Trail!.Verdict!.Ok, string.Join(" | ", result.Trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => x.Title)));
        double D(string key) => ConnectionChecks.Dimension(model.Members.First(m => m.Id == 3), key)!.Value;
        var (bf, tf, d, tw) = (D("bf"), D("tf"), D("d"), D("tw"));
        var area = 2 * bf * tf + (d - 2 * tf) * tw;
        Assert.Equal(150 * bf * tf / area, result.Trail.All().Single(x => x.Title == "Força na tala da mesa").Value, 6);
        Assert.Contains(result.Trail.All(), x => x.Title.StartsWith("Solda do toco no apoio", StringComparison.Ordinal));
        Assert.Equal("I bracing splice full gusset simple", RevitConnections.Map(model, c).RevitType);
    }

    private sealed class Pull(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, memberId == 3 ? n : 0, 0, 0, 0, 0, 0), new SectionForces(1, memberId == 3 ? n : 0, 0, 0, 0, 0, 0)];
    }
}
