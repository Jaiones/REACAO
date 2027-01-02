using System.Globalization;
using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver.Tests;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Exemplos de C. F. Bocchi Júnior, <i>Lajes nervuradas de concreto armado: projeto e execução</i>, dissertação de mestrado,
/// EESC-USP, São Carlos, 1995 (NBR 6118 da época), pelo caminho do usuário. Só os esforços se comparam com os do texto; a
/// armadura e a flecha mudaram com a norma. Bordas rígidas sem torção, como os apoios do texto.
/// </summary>
public sealed class BocchiNervuradasTests(ITestOutputHelper output)
{
    private static readonly Material C20 = Reacao.Catalogs.Materials.Concrete.FromFck(20).ToCoreMaterial();

    private void Near(string item, double text, double actual, double relative)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"@{item}|{text:0.####}|{actual:0.####}"));
        Assert.True(Math.Abs(actual - text) <= relative * Math.Abs(text), $"{item}: tese {text}, Reação {actual}");
    }

    private static SlabSystem Ribbed(double s, double bw, double h, double hf, bool twoWay) =>
        new(SlabType.Ribbed) { TwoWay = twoWay, RibSpacing = s, RibWidth = bw, TotalHeight = h, Topping = hf, Direction = twoWay ? new(1, 0, 0) : new(0, 1, 0) };

    // Lajes de largura w (em x) entre os y dados, com vigas em x e em y só entre y0 e y1, revestimento g e sobrecarga q.
    private static StructuralModel Model(SlabSystem system, double w, double[] lines, double y0, double y1, double mesh, double g = 1, double q = 2)
    {
        var m = new StructuralModel();
        var (pp, finish, live) = (new LoadCase("PP", true) { Nature = LoadNature.Permanent }, new LoadCase("G") { Nature = LoadNature.Permanent }, new LoadCase("Q") { Nature = LoadNature.Variable });
        foreach (var c in new[] { pp, finish, live })
            m.AddLoadCase(c);
        for (var i = 0; i + 1 < lines.Length; i++)
        {
            m.SetPlate(new Plate(1 + i, [new(0, lines[i], 3), new(w, lines[i], 3), new(w, lines[i + 1], 3), new(0, lines[i + 1], 3)], system.TotalHeight!.Value, C20, mesh)
            { System = system, LocalAxisX = new Vector3(1, 0, 0) });
            finish.Add(new PlatePressure(1 + i, -g));
            live.Add(new PlatePressure(1 + i, -q));
        }

        Node[] n = [m.AddNode(1, 0, y0, 3), m.AddNode(2, w, y0, 3), m.AddNode(3, w, y1, 3), m.AddNode(4, 0, y1, 3)];
        var beam = new RectangleSection(0.20, 5).ToCoreSection();
        for (var i = 0; i < 4; i++)
        {
            m.AddSupport(new Support(n[i], [i is 0 or 3, true, true, false, false, false]));
            m.AddMember(new Member(1 + i, n[i], n[(i + 1) % 4], beam, C20) { Design = new MemberDesign { Role = MemberRole.Beam } }.WithModifiers(new StiffnessModifiers(Torsion: 1e-6)));
        }

        m.AddCombination(new LoadCombination("ELU", [(pp, 1.4), (finish, 1.4), (live, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(pp, 1), (finish, 1), (live, 0.2)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(pp, 1), (finish, 1), (live, 0.4)]) { Kind = CombinationKind.ServiceFrequent });
        return m;
    }

    private static (ResultSet Set, IReadOnlyList<RibbedSlabRow> Rows) Run(StructuralModel m)
    {
        var set = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m));
        Assert.False(set.HasErrors);
        var rows = SlabChecks.Ribbed(m, set);
        Assert.All(rows, r => Assert.Null(r.Error));
        return (set, rows);
    }

    /// <summary>
    /// Exemplo 4 (p. 104-110): 6 × 12 m numa direção, nervuras a cada 50 cm, h = 25 cm, mesa de 4 cm: 10,53 kN·m e 7,26 kN por nervura.
    /// A capa em casca leva um terço da cortante; sem ela a nervura saía com 4,71 kN e passava, e o valor mudava com a malha.
    /// Com 6 cm as duas barras não cabem (o texto alarga a nervura para 8 cm, p. 107).
    /// </summary>
    [Theory]
    [InlineData(0.25)]
    [InlineData(0.125)]
    public void Uma_direcao_cortante_da_nervura_no_equilibrio(double mesh)
    {
        var row = Assert.Single(Run(Model(Ribbed(0.50, 0.06, 0.25, 0.04, false), 12, [0, 6], 0, 6, mesh)).Rows);
        Near("Ex. 4 M", 10.53, row.MdPositive / 1.4, 0.03);
        Near("Ex. 4 V", 7.26, row.Vd / 1.4, 0.06);
        Assert.True(row.ShearUtilization > 1 && !row.Ok);
        Assert.Contains(row.Pending, p => p.Code == "NERVURA_BARRAS");
    }

    /// <summary>
    /// Exemplo 6 (p. 119-124): vão de 6 m com balanços de 2 m: −4,68 e +5,85 kN·m e 7,02 kN por nervura, com uma placa só sobre as
    /// vigas ou com uma por vão. Nos dois jeitos: limite de flecha pelo vão de 6 m, e não pelos 10 m da placa, e negativos
    /// até a ponta dos balanços.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Balancos_uma_placa_ou_uma_por_vao(bool split)
    {
        var m = Model(Ribbed(0.50, 0.06, 0.25, 0.04, false), 12, split ? [0, 2, 8, 10] : [0, 10], 2, 8, 0.25);
        var (set, rows) = Run(m);
        Near("Ex. 6 M+", 5.85, rows.Max(r => r.MdPositive) / 1.4, 0.03);
        Near("Ex. 6 M−", -4.68, rows.Min(r => r.MdNegative) / 1.4, 0.05);
        Near("Ex. 6 V", 7.02, rows.Max(r => r.Vd) / 1.4, 0.05);
        Assert.Equal(0.024, rows[split ? 1 : 0].Service!.SlabLimit!.Value, 6);
        if (split)
        {
            Assert.Equal(rows[0].Vd, rows[2].Vd, 0.01 * rows[0].Vd); // os dois balanços são iguais
            Assert.True(rows[0].Service!.Wk > 0); // no balanço só há momento negativo
        }

        var steel = SlabChecks.RibbedSteel(m, set);
        var top = steel.SelectMany(s => ConcreteMemberDesigner.RibbedRebars(m, s.Key, s.Value.AsPerRib, s.Value.AsTopPerRib)!.Bars).Where(b => b.Mark.StartsWith("N3", StringComparison.Ordinal)).ToList();
        foreach (var (beam, tip) in new[] { (2.0, 0.0), (8.0, 10.0) })
        {
            Assert.Contains(top, b => b.Points.Min(p => p.Y) is var y0 && b.Points.Max(p => p.Y) is var y1 && y0 < beam - 1 && y1 > beam + 1
                && Math.Min(Math.Abs(y0 - tip), Math.Abs(y1 - tip)) < 0.04);
        }
    }

    /// <summary>
    /// Exemplos 1 e 2 (p. 83-100): 6,48 × 6,48 m em duas direções. Cortante de 11,25 e 5,16 kN por nervura. O momento não se compara: a
    /// grelha do texto dá 11,76 kN·m no exemplo 1, e as mesmas barras recalculadas dão 17,0 (o Reação, 15,0).
    /// Exemplo 1, entre-eixo de 1,08 m: a mesa pede armadura própria (p. 92: 0,23 kN·m/m e mínima de 1,05 cm²/m) e as nervuras,
    /// estribos (p. 91).
    /// </summary>
    [Fact]
    public void Duas_direcoes_mesa_e_estribos()
    {
        var m = Model(Ribbed(1.08, 0.08, 0.20, 0.07, true), 6.48, [0, 6.48], 0, 6.48, 0.27);
        var (set, rows) = Run(m);
        var one = Assert.Single(rows);
        Near("Ex. 1 V", 11.25, one.Vd / 1.4, 0.06);
        Assert.NotNull(one.Flange);
        var flange = one.Flange.Value;
        // q·ℓ0²/12 com q = 1,4·(0,07·25 + 1 + 2) e ℓ0 = 1,00 m: contra o texto (placa engastada nos quatro lados), a favor da segurança.
        Assert.Equal(1.4 * 4.75 / 12, flange.Md, 3);
        Assert.True(flange.Ok && flange.Md / 1.4 > 0.23 && flange.As >= 1.05e-4);
        Assert.DoesNotContain(one.Pending, p => p.Code == "NERVURA_ESTRIBOS");
        var steel = SlabChecks.RibbedSteel(m, set).Values.Single();
        var bars = ConcreteMemberDesigner.RibbedRebars(m, 1, steel.AsPerRib, steel.AsTopPerRib, cross: steel.Cross, stirrups: steel.Stirrups)!.Bars;
        var mesh = bars.First(b => b.Mark == "N5");
        // Um conjunto de estribos por nervura, nas duas direções, com a área pedida.
        foreach (var mark in new[] { "N11", "N12" })
        {
            var hoops = bars.Where(b => b.Mark == mark).ToList();
            Assert.Equal(6, hoops.Count);
            Assert.All(hoops, b => Assert.True((b.Kind == RebarKind.Stirrup ? 2 : 1) * Math.PI * b.Diameter * b.Diameter / 4 / b.Spacing >= one.AswPerS - 1e-9));
        }

        Assert.True(Math.PI * mesh.Diameter * mesh.Diameter / 4 / mesh.Spacing >= flange.As - 1e-9);

        var two = Assert.Single(Run(Model(Ribbed(0.54, 0.04, 0.20, 0.04, true), 6.48, [0, 6.48], 0, 6.48, 0.27)).Rows);
        Near("Ex. 2 V", 5.16, two.Vd / 1.4, 0.05);
        Assert.False(two.GeometryOk); // nervura de 4 cm: abaixo dos 5 cm de 13.2.4.2
        Assert.Null(two.Flange);
    }

    /// <summary>Cap. 5 (p. 155-170): vigotas pré-moldadas biapoiadas a cada 40 cm, L1 (h 12, 4,37 kN·m/m) e L3 (h 20, 9,76 kN·m/m).</summary>
    [Theory]
    [InlineData(0.12, 3.00, 0.98, 4.37)]
    [InlineData(0.20, 4.05, 1.46, 9.76)]
    public void Vigota_biapoiada(double h, double span, double g, double moment)
    {
        var system = Ribbed(0.40, 0.08, h, 0.04, false) with { Type = SlabType.PrecastJoist, PinnedRibs = true, Product = "VT" };
        var row = Assert.Single(Run(Model(system, 4.8, [0, span], 0, span, 0.40, g, 1.5)).Rows);
        Near($"Cap. 5, h {h}, M", moment, row.MdPositive / 1.4 / 0.40, 0.03);
        Assert.InRange(row.Vd / 1.4, 0.90 * 4 * moment * 0.40 / span, 1.02 * 4 * moment * 0.40 / span);
    }
}
