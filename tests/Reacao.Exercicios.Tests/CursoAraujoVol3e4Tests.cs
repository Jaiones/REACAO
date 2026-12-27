using System.Globalization;
using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Codes.Stability;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Solver.Tests;
using ShellForces = Reacao.Solver.ShellForces;
using Reacao.Editor.Document;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Exemplos resolvidos de J. M. de Araújo, <i>Curso de Concreto Armado</i>, 3. ed., Editora Dunas, 2010 (NBR 6118:2003), vol. 3
/// (pilares e estabilidade global) e vol. 4 (consolos, reservatórios, lajes nervuradas e lisas, fundações).
/// </summary>
public sealed class CursoAraujoVol3e4Tests(ITestOutputHelper output)
{
    private void Near(string item, double book, double actual, double relative = 0.02, double absolute = 0)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"@{item}|{book:0.####}|{actual:0.####}"));
        Assert.True(Math.Abs(actual - book) <= Math.Max(absolute, relative * Math.Abs(book)), $"{item}: livro {book}, Reação {actual}");
    }

    private static readonly ConcreteDesignParameters C20 = new(20), C25 = new(25);

    // Seção b × h com n barras por camada, camadas igualmente espaçadas com d' da face; área total em cm².
    private static RectangularColumnSection Layers(double b, double h, int layers, int perLayer, double cover, double area, double fck = 20) =>
        new(b, h, (from i in Enumerable.Range(0, layers)
                   from j in Enumerable.Range(0, perLayer)
                   select new ReinforcingBar(-b / 2 + cover + j * (b - 2 * cover) / (perLayer - 1), -h / 2 + cover + i * (h - 2 * cover) / (layers - 1), area * 1e-4 / (layers * perLayer))).ToList(),
            new(fck), fibers: 200);

    // Área total (cm²) que leva o aproveitamento a 1.
    private static double Needed(Func<double, RectangularColumnSection> section, double nd, double mx, double my)
    {
        var (lo, hi) = (0.01, 100.0);
        while (hi - lo > 1e-3)
        {
            var a = (lo + hi) / 2;
            if (section(a).Utilization(nd, mx, my) > 1) lo = a; else hi = a;
        }

        return hi;
    }

    /// <summary>Vol. 3, tab. 2.9.1 (p. 40) e 5.4.1 (p. 78): 20 × 40, d' = 4 cm.</summary>
    [Fact]
    public void Pilar_curto_armadura()
    {
        double[] fck = [20, 25, 30, 40, 50], two = [15.70, 12.41, 10.63, 9.00, 8.03], four = [24.95, 21.31, 18.53, 13.86, 10.93];
        for (var i = 0; i < 5; i++)
        {
            // Acima de C40, ηc da edição de 2023 (8.2.10.1).
            var tolerance = fck[i] > 40 ? 0.09 : 0.02;
            Near($"Pilar curto, 2 camadas, C{fck[i]}: As", two[i], Needed(a => Layers(0.20, 0.40, 2, 2, 0.04, a, fck[i]), 574, 143.5, 0), tolerance);
            Near($"Pilar curto, 4 camadas, C{fck[i]}: As", four[i], Needed(a => Layers(0.20, 0.40, 4, 2, 0.04, a, fck[i]), 574, 143.5, 0), tolerance);
        }

        // O livro usa 0,80·fcd na oblíqua (zona comprimida que estreita para a borda); 17.2.2 e o Reação seguem com 0,85·fcd na
        // seção retangular.
        foreach (var (n, mx, my, a) in new[] { (800.0, 20.0, 0.0, 14.08), (800, 0, 40, 13.69), (800, 20, 20, 15.90), (800, 20, 40, 20.48) })
            Near($"Oblíqua, Nk {n}, Mxk {mx}, Myk {my}: As", a, Needed(x => Layers(0.20, 0.40, 3, 2, 0.04, x), 1.4 * n, 1.4 * my, 1.4 * mx), 0.07);
    }

    /// <summary>Vol. 3, 6.5 e 6.6 (p. 111 a 119): 20 × 40, ℓe = 8 m, Nk = 800 kN, e1 = 4 cm.</summary>
    [Fact]
    public void Pilar_esbelto_isolado()
    {
        const double nd = 1120;
        var r = ColumnSecondOrder.Design(0.20, 0.40, 8, nd, nd * 0.04, nd * 0.04, C20, alphaBIsOne: true, minimumFloor: false);
        Near("Pilar de 8 m: λ", 69, r.Lambda);
        Near("Pilar de 8 m: Md", 104.50, r.MdTotal);
        Near("Pilar de 8 m: As", 19.21, Needed(a => Layers(0.20, 0.40, 2, 2, 0.04, a), nd, r.MdTotal, 0));
        var ec = ColumnSecondOrder.CreepEccentricity(800 * 0.04, 800, 0, 2.5, 4237 * 64 / 10.0 / (0.2 * 0.064 / 12), 0.2 * 0.064 / 12, 8);
        Near("Pilar de 8 m: ec", 3.16, ec * 100);
        Near("Pilar de 8 m com fluência: As", 24.75, Needed(a => Layers(0.20, 0.40, 2, 2, 0.04, a), nd, r.MdTotal + nd * ec, 0));
    }

    /// <summary>Vol. 3, 6.8 (p. 123): lâminas de pilar-parede em U, λ = ℓe·√12/t.</summary>
    [Fact]
    public void Pilar_parede_comprimento_equivalente()
    {
        Near("Lâmina com as duas bordas apoiadas: le", 100, 100 * WallColumn.EquivalentLength(WallEdges.BothSupported, 4, 2));
        Near("Lâmina com uma borda livre: le", 285, 100 * WallColumn.EquivalentLength(WallEdges.OneSupported, 4, 2.10));
    }

    /// <summary>Vol. 3, 7.4 (p. 159 a 177): pilares contraventados de edifício, C20, ℓe = 4 m, Nd = 1200 kN, φ = 2,5.</summary>
    [Fact]
    public void Pilares_de_edificio()
    {
        const double nd = 1200, eci = 25_422e3;
        double Creep(double b, double h, double e) => ColumnSecondOrder.CreepEccentricity(857 * e, 857, 0.01, 2.5, eci, b * h * h * h / 12, 4);

        var x = ColumnSecondOrder.Design(0.50, 0.20, 4, nd, 0, 0, C20);
        Near("Intermediário, x: e1,min", 2.1, 100 * x.M1dMin / nd);
        Near("Intermediário, x: e1 + e2", 5.04, 100 * x.MdTotal / nd);
        var ec = Creep(0.50, 0.20, 0);
        Near("Intermediário, x: ec", 0.62, 100 * ec);
        Near("Intermediário, x: As", 25.67, Needed(a => Layers(0.50, 0.20, 2, 4, 0.04, a), nd, x.MdTotal + nd * ec, 0), 0.04);
        // ℓe/h = 8 nesta direção: λ = 28 < λ1, a norma dispensa a 2ª ordem que o livro soma (1,18 cm).
        var y = ColumnSecondOrder.Design(0.20, 0.50, 4, nd, 0, 0, C20);
        Assert.False(y.SecondOrderConsidered);
        Near("Intermediário, y: e1,min", 3.0, 100 * y.M1dMin / nd);
        Near("Intermediário, y: As", 5.80, Needed(a => Layers(0.20, 0.50, 4, 2, 0.04, a), nd, nd * 0.0418, 0), 0.09);

        // Curvatura reversa, +20 e −15 kN·m: M1d,mín com 2ª ordem governa (15.3.2), como na situação de cálculo do livro.
        var end = ColumnSecondOrder.Design(0.50, 0.20, 4, nd, 1.4 * 20, -1.4 * 15, C20);
        var creep = Creep(0.50, 0.20, Math.Max(0.6 * 2.33 - 0.4 * 1.75, 0.4 * 2.33) / 100);
        Near("Extremidade, x: ec", 1.20, 100 * creep);
        Near("Extremidade, x: e", 6.24, 100 * (end.MdTotal / nd + creep));
        Near("Extremidade, x: As", 29.00, Needed(a => Layers(0.50, 0.20, 2, 5, 0.04, a), nd, end.MdTotal + nd * creep, 0), 0.03);
        Near("Canto, situação 5: As", 14.17, Needed(a => Layers(0.25, 0.50, 4, 2, 0.04, a), nd, 22.32, 65.16), 0.12);

        // Pelo programa: a mesma excentricidade total sem a fluência, que a norma só exige com λ > 90 (15.8.4).
        foreach (var (id, top, bottom) in new[] { ("Intermediário", 0.0, 0.0), ("Extremidade", 28, -21) })
        {
            var m = new StructuralModel();
            m.AddNode(1, 0, 0, 0);
            m.AddNode(2, 0, 0, 4);
            m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(0.50, 0.20).ToCoreSection(), Reacao.Catalogs.Materials.Concrete.FromFck(20).ToCoreMaterial())
                { Design = new MemberDesign { Role = MemberRole.Column } });
            var check = new ConcreteMemberDesigner().Check(m, new Forces(new(0, -nd, 0, 0, 0, bottom, 0), new(4, -nd, 0, 0, 0, top, 0))).Single().Checks.Single(c => c.Id == "FLEXO_COMPRESSAO");
            double Value(string name) => check.Trail.Symbols.Single(k => k.Name == name).Value;
            Near($"{id}, no programa: e1 + e2", 5.04, 100 * Value("Md,tot,y") / nd);
        }
    }

    private sealed class Forces(params SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    /// <summary>Vol. 3, 6.2 (p. 91 a 94): parâmetro α e rigidez equivalente do pórtico de 15 andares.</summary>
    [Fact]
    public void Estabilidade_global()
    {
        Near("Pilar-parede: αx", 0.45, GlobalStability.Alpha(25, 25_000, 25_760e3 * 3.02, 8).Alpha);
        Near("Pilar-parede: αy", 1.06, GlobalStability.Alpha(25, 25_000, 25_760e3 * 0.54, 8).Alpha);
        var m = new StructuralModel(ModelSpace.PlaneXZ);
        var c25 = new Material("C25", 27_200e3, 0, 27_200e3 / 2.4);
        for (var i = 0; i < 3; i++)
        {
            m.AddSupport(Support.Fixed(m.AddPlaneNode(100 * i, 5 * i, 0)));
            for (var k = 1; k <= 15; k++)
            {
                m.AddPlaneNode(100 * i + k, 5 * i, 4 * k);
                m.AddMember(new Member(1000 * i + k, m.GetNode(100 * i + k - 1), m.GetNode(100 * i + k), Section.Plane("P 20x50", 0.10, 0.7 * 0.20 * 0.125 / 12), c25));
                if (i > 0)
                    m.AddMember(new Member(1000 * i + 500 + k, m.GetNode(100 * i - 100 + k), m.GetNode(100 * i + k), Section.Plane("V 20x60", 0.12, 0.35 * 0.0036), c25));
            }
        }

        var top = new LoadCase("topo").Add(new NodalLoad(m.GetNode(15), Fx: 100));
        Near("Pórtico, força no topo: EI equivalente (10⁶)", 27.34, 100 * Math.Pow(60, 3) / 3 / LinearStaticAnalysis.Run(m, top).Displacement(15).Ux / 1e6);
        var uniform = new LoadCase("vento");
        for (var k = 1; k <= 15; k++) uniform.Add(new NodalLoad(m.GetNode(k), Fx: k < 15 ? 40 : 20));
        Near("Pórtico, carga uniforme: EI equivalente (10⁶)", 21.90, GlobalStability.EquivalentStiffness(600, 60, LinearStaticAnalysis.Run(m, uniform).Displacement(15).Ux) / 1e6);
    }

    /// <summary>Vol. 4, 2.5 (p. 48 a 51): flexo-tração, 15 × 40, d = 36, d' = 4 cm, C20, Nd = 300 kN.</summary>
    [Fact]
    public void Flexo_tracao()
    {
        foreach (var (md, top, bottom) in new[] { (40.0, 0.58, 6.27), (80, 0, 8.94), (160, 3.13, 15.35) })
        {
            RectangularColumnSection Scaled(double factor) => new(0.15, 0.40, new[] { (Y: 0.16, A: top), (Y: -0.16, A: bottom) }.Where(b => b.A > 0)
                .SelectMany(b => new[] { -0.035, 0.035 }.Select(x => new ReinforcingBar(x, b.Y, factor * b.A * 1e-4 / 2))).ToList(), C20, fibers: 200);
            var needed = new[] { 1, -1 }.Min(sign => Needed(Scaled, -300, sign * md, 0));
            Near($"Flexo-tração, Nd 300 e Md {md}: As + As'", top + bottom, needed * (top + bottom), 0.03);
        }
    }

    /// <summary>Vol. 4, 4.4 (p. 110 a 113) e 5.5 (p. 140 a 152): vigas-parede.</summary>
    // Na parede 1, o Reação fica em z = 2a = 1,37 m (biela até tg θ = 2, 22.3.1), abaixo do 1,54 m do livro (As = 0,69 cm²).
    [Theory]
    [InlineData("4.4", 3.0, 2.0, 0.15, 53.2, 71.4, 0.20, 20, 1.35, 0.91)]
    [InlineData("5.5, par. 1", 2.78, 2.5, 0.15, 46.2, 67.3, 0.15, 25, 1.373, 0.774)]
    [InlineData("5.5, par. 3", 4.78, 2.5, 0.15, 176.4, 147.9, 0.15, 25, 1.84, 2.2)]
    public void Viga_parede(string id, double l, double h, double b, double md, double rd, double support, double fck, double z, double steel)
    {
        var r = DeepBeam.SimplySupported(l, h, b, md, rd, support, new(fck));
        Near($"Viga-parede {id}: z", z, r.Arm);
        Near($"Viga-parede {id}: As", steel, r.As * 1e4);
    }

    /// <summary>Vol. 4, 4.5 (p. 122 a 125): consolo.</summary>
    [Fact]
    public void Consolo()
    {
        var r = Corbel.Design(140, 0, 0.10, 0.20, 0.30, 0.25, 0.10, C25, gammaN: 1);
        // a/d = 0,4: consolo muito curto, pelo atrito-cisalhamento da NBR 9062:2017 (7.3.5.4), 0,8·Fd/(1,4·fyd). O livro usa bielas
        // e tirantes com a carga a a + c/2 = 15 cm da face, 2,42 cm².
        Assert.True(r.VeryShort);
        Near("Consolo: As", 0.8 * 140 / 1.4 / 43.478, r.TieSteel * 1e4);
        Near("Consolo: tensão no apoio", 7.0, r.StrutStress / 1000);
    }

    /// <summary>Vol. 4, 7.5 (p. 235 a 238): punção em pilar interno 40 × 40, d = 20 cm, C30.</summary>
    [Fact]
    public void Puncao()
    {
        var r = Punching.Interior(0.40, 0.40, 0.20, 0.20, 0.0047, 0.0047, 527, new(30));
        Near("Punção: τ na face", 1.65, r.TauSdC / 1000);
        Near("Punção: τRd2", 5.09, r.TauRd2 / 1000);
        Near("Punção: τSd", 0.64, r.TauSdC1 / 1000);
        Near("Punção: τRd1", 0.62, r.TauRd1 / 1000);
        // fywd = 300 MPa como no livro, que desconta 0,75·τRd1 com valores arredondados; 19.5.3.3 desconta 0,10/0,13 = 0,77.
        Near("Punção: Asw", 2.40, r.AswRequired * 1e4 * Punching.Fywd(0.20) / 300e3, 0.11);
    }

    /// <summary>
    /// Vol. 4, tab. 5.8.2 a 5.8.5 e fig. 5.8.1 (p. 165 a 170), método dos elementos finitos: caixa a × b × c com a água empurrando
    /// paredes e fundo, tampa como apoio simples e arestas sem deslocamento. No caso 4 o livro não diz em que ponto da parede leu.
    /// </summary>
    [Theory]
    [InlineData("Reservatório 1", 2, 2, 2, 20, 20, new[] { 1.89, 1.89, -3.29, -3.29, -1.99, 0.90, 0.88, 0.90, 0.88 })]
    [InlineData("Reservatório 2", 2, 4, 2, 20, 20, new[] { 3.72, 1.37, -3.48, -5.65, -2.08, 0.84, 0.82, 0.68, 1.88 })]
    [InlineData("Reservatório 3", 2, 2, 4, 40, 40, new[] { 3.54, 3.54, -6.76, -6.76, -7.56, 3.76, 2.04, 3.76, 2.04 })]
    [InlineData("Reservatório 4", 4, 4, 1, 10, 10, new[] { 4.11, 4.11, -6.02, -6.02, 0.83 })]
    [InlineData("Reservatório do exemplo", 2.78, 4.78, 2.50, 24, 29, new[] { 10.55, 4.43, -9.88, -13.69, -3.27, 1.38, 1.86, 1.00, 2.82 })]
    public void Reservatorio(string id, double a, double b, double c, double wall, double floor, double[] book)
    {
        var m = new StructuralModel();
        const double size = 0.10;
        var p = new PanelProperties(0.15, new Material("C25", 25e6, 0, 25e6 / 2.4));
        Vector3 V(double x, double y, double z) => new(x, y, z);
        var bottom = PanelMesher.Rectilinear(m, [V(0, 0, 0), V(0, b, 0), V(a, b, 0), V(a, 0, 0)], size, p, through: [V(a / 2, b / 2, 0)]);
        // Normais para fora da caixa.
        var walls = new[]
        {
            PanelMesher.Rectilinear(m, [V(0, 0, 0), V(a, 0, 0), V(a, 0, c), V(0, 0, c)], size, p, through: [V(a / 2, 0, c / 2)]),
            PanelMesher.Rectilinear(m, [V(a, 0, 0), V(a, b, 0), V(a, b, c), V(a, 0, c)], size, p, through: [V(a, b / 2, c / 2)]),
            PanelMesher.Rectilinear(m, [V(a, b, 0), V(0, b, 0), V(0, b, c), V(a, b, c)], size, p, through: [V(a / 2, b, c / 2)]),
            PanelMesher.Rectilinear(m, [V(0, b, 0), V(0, 0, 0), V(0, 0, c), V(0, b, c)], size, p, through: [V(0, b / 2, c / 2)]),
        };
        foreach (var n in m.Nodes.Where(n => (n.Z < 1e-9 ? 1 : 0) + (n.Z > c - 1e-9 ? 1 : 0) + (n.X < 1e-9 || n.X > a - 1e-9 ? 1 : 0) + (n.Y < 1e-9 || n.Y > b - 1e-9 ? 1 : 0) >= 2))
            m.AddSupport(new Support(n, [true, true, true, false, false, false]));
        var g = new LoadCase("água");
        foreach (var s in bottom.Shells) g.Add(new ShellPressure(s, -floor, ShellLoadDirection.GlobalZ));
        foreach (var w in walls) g.AddHydrostatic(w.Shells, wall / c, c);
        var r = LinearStaticAnalysis.Run(m, g);
        ShellForces At(PanelMesh s, double x, double y, double z) => r.ShellAtNode(s.Nodes.MinBy(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y) + Math.Abs(n.Z - z))!.Id, s.Shells);
        // Positivo com tração por fora da caixa: a normal dos elementos aponta para fora, e mx > 0 traciona a face −z.
        double Inner(PanelMesh s, Func<ShellForces, double> f) => s.Nodes.Max(n => -f(At(s, n.X, n.Y, n.Z)));
        double Corner(PanelMesh s) => s.Nodes.Where(n => Math.Abs(n.X) + Math.Abs(n.Y) < 1e-6).Select(n => -At(s, 0, 0, n.Z).Mx).MaxBy(Math.Abs);
        var (p1, p3) = (walls[0], walls[3]);
        Near($"{id}: fundo Mx", book[0], Inner(bottom, f => f.Mx), 0.05);
        Near($"{id}: fundo My", book[1], Inner(bottom, f => f.My), 0.05);
        if (book.Length > 5)
        {
            Near($"{id}: parede 1 Mh", book[5], Inner(p1, f => f.Mx), 0.05);
            Near($"{id}: parede 1 Mv", book[6], Inner(p1, f => f.My), 0.05);
            Near($"{id}: parede 3 Mh", book[7], Inner(p3, f => f.Mx), 0.05);
            Near($"{id}: parede 3 Mv", book[8], Inner(p3, f => f.My), 0.05);
        }

        // Nas arestas o livro usa malha mais aberta e avisa que ela "tem que ser bem refinada"; aqui 10 e 5 cm dão o mesmo.
        Near($"{id}: ligação parede 1 e fundo", book[2], -At(p1, a / 2, 0, 0).My, 0.16);
        Near($"{id}: ligação parede 3 e fundo", book[3], -At(p3, 0, b / 2, 0).My, 0.16);
        Near($"{id}: ligação das paredes", book[4], Corner(p1), 0.09);
    }

    /// <summary>Vol. 4, 6.4 (p. 184 a 193): nervurada de 8,20 × 10,20 m, nervuras de 10 cm a cada 60, h = 30, capa de 5 cm, C25.</summary>
    [Fact]
    public void Laje_nervurada()
    {
        Near("Nervurada: espessura equivalente", 20.3, 100 * SlabGeometry.EquivalentBendingThickness(0.60, 0.10, 0.30, 0.05), 0.03);
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.60, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05, Direction = new Vector3(1, 0, 0) };
        var m = new StructuralModel();
        var g = new LoadCase("p") { Nature = LoadNature.Permanent };
        m.AddLoadCase(g);
        var c25 = new Material("C25", 27_208e3, 0, 27_208e3 / 2.4);
        // Contorno sem deslocamento vertical: vigas muito altas, sem torção. Placa maciça de 20,3 cm, como o livro.
        Vector3[] corners = [new(0, 0, 0), new(8.2, 0, 0), new(8.2, 10.2, 0), new(0, 10.2, 0)];
        for (var i = 0; i < 4; i++)
        {
            m.AddNode(i + 1, corners[i].X, corners[i].Y, 0);
            m.AddSupport(new Support(m.GetNode(i + 1), [corners[i].X == 0, corners[i].Y == 0, true, false, false, true]));
        }

        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 1, m.GetNode(i + 1), m.GetNode((i + 1) % 4 + 1), new RectangleSection(0.20, 5).ToCoreSection(), c25) { Design = new MemberDesign { Role = MemberRole.Beam } }.WithModifiers(new StiffnessModifiers(Torsion: 1e-6)));
        (double W, double Mx, double My) Center(SlabSystem? type)
        {
            m.SetPlate(new Plate(1, corners, type is null ? 0.203 : 0.30, c25, 0.30) { LocalAxisX = new Vector3(1, 0, 0), System = type });
            var set = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m));
            var state = (Reacao.Solver.AnalysisResult)set.States.First(x => x.Name == "p").State!;
            var node = set.Model!.Shells.SelectMany(s => s.Nodes).MinBy(k => Math.Abs(k.X - 4.1) + Math.Abs(k.Y - 5.1))!;
            var f = state.ShellAtNode(node.Id);
            return (-state.Displacement(node.Id).Uz, f.Mx, f.My);
        }

        g.Add(new PlatePressure(1, -7.16));
        var solid = Center(null);
        Near("Nervurada como placa: flecha inicial (cm)", 0.82, 100 * solid.W * 5.96 / 7.16, 0.03);
        Near("Nervurada como placa: Mx", 30.19, solid.Mx);
        Near("Nervurada como placa: My", 21.47, solid.My);
        // Como nervurada, o Reação só conta a torção da mesa e das almas; a tabela de placa do livro conta a da placa maciça inteira e
        // pede armadura de canto.
        var ribbed = Center(system);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"nervurada no Reação: Mx {ribbed.Mx:0.0}, My {ribbed.My:0.0}"));
        Assert.InRange(ribbed.Mx / solid.Mx, 1.3, 1.7);
        // Cada direção com o aço dela: a longa pede bem menos que a curta (antes a curta armava as duas).
        m.AddCombination("ELU", (g, 1.4));
        var row = Reacao.Editor.Results.SlabChecks.Ribbed(m, LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m))).Single();
        var (x, y) = row.Ways!.Value;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"por nervura: Md {x.MdPositive:0.0} e {y.MdPositive:0.0}; As {x.AsPositive * 1e4:0.00} e {y.AsPositive * 1e4:0.00}; {row.Error}"));
        Assert.True(y.AsPositive < 0.8 * x.AsPositive);

        var d = SlabTypeDesign.RibFlexure(system, 0.265, 1.4 * 18.11, C25);
        Near("Nervurada, x: As", 2.25, d.As * 1e4);
        Near("Nervurada, y: As", 1.59, SlabTypeDesign.RibFlexure(system, 0.265, 1.4 * 12.88, C25).As * 1e4);
        Near("Nervurada: τwu", 0.67, 14.35 / SlabTypeDesign.RibShear(system, 0.265, 14.35, 2.45e-4, C25).Utilization / (0.10 * 0.265) / 1000);
        Near("Nervurada, y: τwu", 0.62, 14.35 / SlabTypeDesign.RibShear(system, 0.265, 14.35, 1.57e-4, C25).Utilization / (0.10 * 0.265) / 1000);
    }

    /// <summary>Vol. 4, 7.4 (p. 222 a 225): laje lisa de 21 × 12 m com apoio simples no contorno e quatro pilares internos.</summary>
    [Fact]
    public void Laje_lisa()
    {
        var m = new StructuralModel();
        var cols = (from x in new[] { 7.0, 14 } from y in new[] { 4.0, 8 } select new Vector3(x, y, 0)).ToList();
        var mesh = PanelMesher.Rectilinear(m, [new(0, 0, 0), new(21, 0, 0), new(21, 12, 0), new(0, 12, 0)], 0.20, new PanelProperties(0.24, new Material("C30", 26e6, 0, 26e6 / 2.4)), through: [.. cols, new(3.5, 6, 0)]);
        bool Column(Node n) => cols.Any(c => Math.Abs(n.X - c.X) + Math.Abs(n.Y - c.Y) < 1e-6);
        foreach (var n in mesh.Nodes.Where(n => Column(n) || n.X < 1e-6 || n.Y < 1e-6 || n.X > 21 - 1e-6 || n.Y > 12 - 1e-6))
            m.AddSupport(new Support(n, [n.X < 1e-6 && n.Y < 1e-6, n.Y < 1e-6, true, false, false, true]));
        var g = new LoadCase("p");
        foreach (var s in mesh.Shells) g.Add(new ShellPressure(s, -10, ShellLoadDirection.GlobalZ));
        var r = LinearStaticAnalysis.Run(m, g);
        double Sum(Func<Node, bool> f) => r.Reactions.Where(x => f(m.GetNode(x.NodeId))).Sum(x => x.Fz);
        Near("Laje lisa: reação do pilar", 326.9, Sum(Column) / 4);
        // Curvas lidas na fig. 7.4.5 e na 7.4.6; sobre o pilar em apoio pontual o momento é um pico que só cresce com a malha.
        ShellForces At(double x, double y) => r.ShellAtNode(mesh.Nodes.MinBy(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y))!.Id);
        Near("Laje lisa: Mx entre pilares", -27, At(7, 6).Mx, 0.05);
        Near("Laje lisa: Mx no vão", 30, At(3.5, 6).Mx, 0.05);
    }

    /// <summary>Vol. 4, 8.5 (p. 266 a 270): sapata 160 × 110 × 35 com pilar de 30 × 20, Nk = 300 kN, C20.</summary>
    [Fact]
    public void Sapata_isolada()
    {
        var r = FoundationDesigner.Footing(1, new FootingData(1.60, 1.10, 0.35, 0.30, 0.20, 0.04, 20, 200), [new("ELS", false, 300), new("ELU", true, 420)]);
        double Value(string check, string symbol) => r.Checks.Single(c => c.Id == check).Trail.Symbols.Single(x => x.Name == symbol).Value;
        Near("Sapata: pressão no solo", 180, Value("SOLO", "σmáx"));
        // h = 35 < (160 − 30)/3 = 43: flexível pela NBR 6118 (22.6.1), rígida pelo (a − ap)/4 do livro. Vai como laje, com a mínima.
        Near("Sapata: As,a", 5.92, Value("FLEXAO_SAPATA", "As,a"), 0.16);
                Near("Sapata, bielas com d no lugar de Z: As,a", 5.92, StrutAndTie.TieSteel(SpreadFooting.Tie(420, 1.60, 0.30, 0.265)!.Value) * 1e4);
        Near("Sapata, bielas com d no lugar de Z: As,b", 4.10, StrutAndTie.TieSteel(SpreadFooting.Tie(420, 1.10, 0.20, 0.265)!.Value) * 1e4);
    }

    /// <summary>Vol. 4, 8.6 (p. 273 a 276): sapata associada, N1 = 400 e N2 = 500 kN a 5 m, σadm = 100 kPa com 10 % de peso próprio.</summary>
    [Fact]
    public void Sapata_associada()
    {
        var r = AssociatedFootings.Combined(400, 0, 500, 5, 6.45, 100 / 1.1);
        Near("Sapata associada: largura", 1.53, r.Width);
        Near("Sapata associada: carga da viga", 139.53, r.LineLoad);
        Near("Sapata associada: momento no pilar 2", 69.8, r.MaxPositive);
        Near("Sapata associada: cortante", 360.4, r.MaxShear);
    }
}
