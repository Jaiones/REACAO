using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Solver;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Vento de ponta a ponta contra exemplos resolvidos de livro: o gerador de casos (q, Ce, Cpi nos panos), a carga que
/// os panos levam às barras e, na treliça, os esforços. Os livros usam a NBR 6123:1988; o gerador roda com a de 2023,
/// porque os dados de 1988 do Reação não têm os telhados. Para estes dois galpões os Cpe das paredes e do telhado são os
/// mesmos nas duas edições (conferido abaixo); a diferença que sobra é a do q, explicada em cada teste.
/// </summary>
public class WindTextbookTests
{
    // Força por metro que os panos de um caso levam à barra, projetada em n (kN/m).
    private static double LinePressure(StructuralModel model, LoadCase load, Member member, Vector3 n)
    {
        var force = Vector3.Zero;
        foreach (var pl in load.PanelLoads)
            foreach (var l in PanelLoadDistribution.Distribute(model, model.FindLoadPanel(pl.Panel)!, pl).Loads.Where(l => l.Member == member))
            {
                var f = (l.StartValue + l.EndValue) / 2 * ((l.EndPosition ?? l.Member.Length) - l.StartPosition);
                force += l.Direction switch
                {
                    LoadDirection.GlobalX => new Vector3(f, 0, 0),
                    LoadDirection.GlobalY => new Vector3(0, f, 0),
                    LoadDirection.GlobalZ => new Vector3(0, 0, f),
                    _ => throw new InvalidOperationException(l.Direction.ToString()),
                };
            }

        return Vector3.Dot(force, n) / member.Length;
    }

    /// <summary>
    /// Galpão de duas águas de W. Pinheiro, Estruturas Metálicas: Cálculos, Detalhes, Exercícios e Projetos, 2ª ed.,
    /// Blucher, cap. 11 (p. 155–171): planta 30 × 20 m, pórticos a cada 6 m, pé-direito 5 m, telhado a 15°, Manaus
    /// (V0 = 30 m/s), S1 = 1, categoria IV, classe B, S3 = 1 (grupo 2 da de 1988; na de 2023 o 1,00 é o grupo 3). Vento a 90° (perpendicular à cumeeira), combinações A
    /// (Cpi = +0,2) e B (Cpi = −0,3), cargas no pórtico intermediário com 6 m de influência.
    /// <para>
    /// Coeficientes: os do livro (paredes +0,7 e −0,4; águas −1,0 e −0,4). Diferenças, todas no q:
    /// <list type="bullet">
    /// <item>Parede: o livro usa q de 0,29 kN/m² até 3 m (S2 = 0,72, fórmula da de 1988 abaixo de 5 m) e 0,32 de 3 a 5 m,
    /// e dá 0,91 kN/m no caso A. A de 2023 não deixa S2 cair abaixo do de 5 m (Tabela 2), então o Reação usa
    /// 0,322 kN/m² na parede toda: 0,966 kN/m, 6% acima.</item>
    /// <item>Telhado: o livro adota o q a 10 m (0,38 kN/m², S2 = 0,83) e dá 2,74 e 1,37 kN/m no caso A. O Reação usa o q
    /// no topo da edificação (cumeeira a 7,68 m, S2 = 0,806): 0,358 kN/m², 5,7% abaixo do livro, que arredondou a altura
    /// para cima.</item>
    /// </list>
    /// </para>
    /// </summary>
    [Fact]
    public void Pinheiro_galpao_duas_aguas_ate_o_portico()
    {
        // q do livro, mesmos fatores (S2 por b·Fr·(z/10)^p da categoria IV, classe B: 0,85·0,98, p = 0,125).
        var e88 = Nbr6123.Edition1988;
        Assert.Equal(0.72, e88.S2(TerrainCategory.IV, BuildingClass.B, 3).Value, 2);
        Assert.Equal(0.76, e88.S2(TerrainCategory.IV, BuildingClass.B, 5).Value, 2);
        Assert.Equal(0.83, e88.S2(TerrainCategory.IV, BuildingClass.B, 10).Value, 2);
        Assert.Equal(0.38, e88.DynamicPressure(30 * 0.83), 2);
        var e23 = Nbr6123.Edition2023;
        Assert.Equal(e23.S2(TerrainCategory.IV, BuildingClass.B, 5).Value, e23.S2(TerrainCategory.IV, BuildingClass.B, 3).Value, 9);

        // Mesmos Cpe nas duas edições (Tabela 4 de 1988 = Tabela 6 de 2023; Tabela 5 = Tabela 7 de 2023).
        foreach (var w in new[] { e88.Coefficients.Walls(5, 20, 30), e23.Coefficients.Walls(5, 20, 30) })
            Assert.Equal((0.7, -0.4), (w.A90, w.B90));
        var roof = e23.Coefficients.TwoSlopeRoof(5, 20, 30, 15).Ce;
        Assert.Equal((-1.0, -0.4), (roof["90:EFI"], roof["90:GHJ"]));

        // Modelo: pórticos (pilares e vigas inclinadas) nos eixos x = 0, 6, …, 30; panos de uma direção entre eixos.
        var ridge = 5 + 10 * Math.Tan(15 * Math.PI / 180);
        var model = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var s = new Section("I", 5e-3, 1e-4, 1e-5, 1e-7);
        var bars = new Dictionary<(int Frame, int Bar), Member>();
        for (var f = 0; f <= 5; f++)
        {
            double x = 6 * f;
            var n = new[] { (0.0, 0.0), (0.0, 5.0), (10.0, ridge), (20.0, 5.0), (20.0, 0.0) }
                .Select((p, i) => model.AddNode(10 * f + i + 1, x, p.Item1, p.Item2)).ToArray();
            for (var i = 0; i < 4; i++)
                bars[(f, i)] = model.AddMember(new Member(10 * f + i + 1, n[i], n[i + 1], s, steel));
        }

        Vector3 P(double x, double y, double z) => new(x, y, z);
        var id = 1;
        void Panel(params Vector3[] outline) =>
            model.SetLoadPanel(new LoadPanel(id++, outline, PanelDistribution.OneWay) { SpanDirection = new Vector3(1, 0, 0) });
        for (var f = 0; f < 5; f++)
        {
            double x0 = 6 * f, x1 = x0 + 6;
            Panel(P(x0, 0, 0), P(x1, 0, 0), P(x1, 0, 5), P(x0, 0, 5));               // parede y = 0
            Panel(P(x0, 20, 0), P(x0, 20, 5), P(x1, 20, 5), P(x1, 20, 0));           // parede y = 20
            Panel(P(x0, 0, 5), P(x1, 0, 5), P(x1, 10, ridge), P(x0, 10, ridge));     // água de y = 0 a 10
            Panel(P(x0, 10, ridge), P(x1, 10, ridge), P(x1, 20, 5), P(x0, 20, 5));   // água de y = 10 a 20
        }

        model.SetLoadPanel(new LoadPanel(id++, [P(0, 0, 0), P(0, 0, 5), P(0, 10, ridge), P(0, 20, 5), P(0, 20, 0)]));   // oitões
        model.SetLoadPanel(new LoadPanel(id++, [P(30, 0, 0), P(30, 20, 0), P(30, 20, 5), P(30, 10, ridge), P(30, 0, 5)]));

        var g = WindCaseGenerator.Generate(model, e23, 30, 1, TerrainCategory.IV, BuildingClass.B, 3, [0.2, -0.3], directions: [90]);
        var qWall = e23.DynamicPressure(30 * e23.S2(TerrainCategory.IV, BuildingClass.B, 5).Value);
        var qRoof = e23.DynamicPressure(30 * e23.S2(TerrainCategory.IV, BuildingClass.B, ridge).Value);
        Assert.Equal(0.322, qWall, 3);
        Assert.Equal(0.358, qRoof, 3);

        // Pórtico do eixo x = 12: pilar de barlavento (y = 0), água de barlavento, água e pilar de sotavento.
        var (sin, cos) = (Math.Sin(15 * Math.PI / 180), Math.Cos(15 * Math.PI / 180));
        var outward = new[] { new Vector3(0, -1, 0), new Vector3(0, -sin, cos), new Vector3(0, sin, cos), new Vector3(0, 1, 0) };
        var book = new Dictionary<double, (double[] C, double[] Line)>
        {
            // Ce − Cpi (positivo = sucção) e kN/m do livro (média da parede nas duas faixas de q).
            [0.2] = ([-0.5, 1.2, 0.6, 0.6], [-0.91, 2.74, 1.37, 1.08]),
            [-0.3] = ([-1.0, 0.7, 0.1, 0.1], [-1.81, 1.60, 0.23, 0.18]),
        };
        foreach (var (cpi, (c, line)) in book)
        {
            var load = g.Cases.Single(k => k.Cpi == cpi).Case;
            for (var i = 0; i < 4; i++)
            {
                var q = i is 0 or 3 ? qWall : qRoof;
                var got = LinePressure(model, load, bars[(2, i)], outward[i]);
                Assert.Equal(q * c[i] * 6, got, 2);
                // Contra o livro: parede 6% acima (q ≥ 0,32 desde o chão), água 5,7% abaixo (q na cumeeira em vez do q a 10 m).
                var ratio = i is 0 or 3 ? qWall / ((0.29 * 3 + 0.32 * 2) / 5) : qRoof / 0.38;
                Assert.Equal(line[i] * ratio, got, 1);
            }
        }

        // Resultante vertical no pórtico, caso A: o livro soma 41,10 kN nas cargas nodais da tesoura (q a 10 m).
        var caseA = g.Cases.Single(k => k.Cpi == 0.2).Case;
        var up = LinePressure(model, caseA, bars[(2, 1)], new Vector3(0, 0, 1)) * bars[(2, 1)].Length
            + LinePressure(model, caseA, bars[(2, 2)], new Vector3(0, 0, 1)) * bars[(2, 2)].Length;
        Assert.Equal(41.10 * qRoof / 0.38, up, 0.1);

        // Memorial rastreável: os mesmos números do livro, pano a pano, com a tabela de origem.
        var memo = g.Memorial!;
        Assert.Equal((30.0, 1.0, "IV", "B", 1.0, 5.0, 30.0, 20.0), (memo.V0, memo.S1, memo.Category, memo.Class, memo.S3, memo.Eave, memo.PlanA, memo.PlanB));
        var at5 = memo.Profile.Single(p => p.Z == 5);
        Assert.Equal(qWall, at5.Q, 3);
        Assert.Equal(30 * at5.S2, at5.Vk, 6);
        Assert.Equal(memo.Profile[^1].Z, ridge, 3);
        var wall0 = memo.Panels.Single(t => t.Panel == 1);   // parede y = 0, barlavento a 90°
        Assert.Equal(("parede", "A", 0.7), (wall0.Kind, wall0.Zones, wall0.Ce));
        Assert.Contains("Tabela 6", wall0.Source);
        var leeWall = memo.Panels.Single(t => t.Panel == 2);
        Assert.Equal(("B", -0.4), (leeWall.Zones, leeWall.Ce));
        var water = memo.Panels.Single(t => t.Panel == 3);
        Assert.Equal(("telhado", "E/F", -1.0), (water.Kind, water.Zones, water.Ce));
        Assert.Equal(qRoof, water.Q, 3);
        Assert.Contains("Tabela 7", water.Source);
        Assert.Equal(("G/H", -0.4), (memo.Panels.Single(t => t.Panel == 4).Zones, memo.Panels.Single(t => t.Panel == 4).Ce));
        // Pressões locais (telhas e fixações), Tabelas 6 e 7 com h/b = 0,25, a/b = 1,5, θ = 15°, q com 0,92·S3:
        // paredes com faixa de min(0,2·20; 5) = 4 m junto às arestas, Cpe médio −0,9; fora dela o menor Ce, −0,8 (A1/B1).
        // Telhado: y = min(5; 0,15·20) = 3 m, x = 7,5 m; oitão (hachurado) −1,4, canto (tracejado) −1,2, cumeeira
        // (pontilhado) −1,2, beiral (listrado) sem valor nesta linha. Cpi máximo 0,2 e mínimo −0,3.
        var clad = 0.92 * 0.92;
        WindLocalPressure Local(int panel) => g.LocalPressures!.Single(l => l.Panel == panel);
        Assert.Equal(("aresta", -0.9), (Local(1).Zone, Local(1).Cpe));
        Assert.Equal(qWall * clad * (-0.9 - 0.2), Local(1).Suction, 3);
        Assert.Equal(qWall * clad * (0.7 + 0.3), Local(1).Pressure, 3);
        Assert.Equal(("geral", -0.8), (Local(9).Zone, Local(9).Cpe));          // parede no meio do galpão (x de 12 a 18)
        Assert.Equal(("hachurado", -1.4), (Local(3).Zone, Local(3).Cpe));      // água junto ao oitão
        Assert.Equal(qRoof * clad * (-1.4 - 0.2), Local(3).Suction, 3);
        Assert.Equal(("pontilhado", -1.2), (Local(11).Zone, Local(11).Cpe));   // água no meio: a cumeeira governa
        Assert.True(Local(3).Suction < -1.5 * qRoof * clad);                    // a telha do oitão leva mais que o pórtico (−1,0 − 0,2)

        var text = memo.ToText();
        Assert.Contains("pano 3 (telhado)", text);
        Assert.Contains("Ce médio = -1", text.Replace("−", "-"));
    }

    // Treliça Howe de Calil & Molina, nós do banzo superior (m) e montantes nos mesmos x.
    private static readonly double[] HoweX = [0, 1.01, 2.64, 4.27, 6.00, 7.73, 9.36, 10.99, 12.00];
    private static readonly double[] HoweZ = [0, 0.27, 0.71, 1.15, 1.61, 1.15, 0.71, 0.27, 0];

    // Esforços normais das 29 barras (+ tração) com as cargas (vertical, horizontal) nos 9 nós do banzo superior.
    private static double[] HoweForces((double V, double H)[] nodal)
    {
        var m = StructuralModel.Plane();
        var mat = new Material("madeira", 1.5e7);
        var s = Section.Plane("6x16", 0.0096, 2.05e-5);
        var top = new Node[9];
        var bottom = new Node[9];
        for (var i = 0; i < 9; i++)
        {
            top[i] = m.AddPlaneNode(i + 1, HoweX[i], HoweZ[i]);
            bottom[i] = i is 0 or 8 ? top[i] : m.AddPlaneNode(20 + i, HoweX[i], 0);
        }

        var id = 1;
        void Bar(Node a, Node b) => m.AddMember(new Member(id++, a, b, s, mat, MemberBehavior.Truss));
        for (var i = 0; i < 8; i++) Bar(bottom[i], bottom[i + 1]);   // 1–8 banzo inferior
        for (var i = 0; i < 8; i++) Bar(top[i], top[i + 1]);         // 9–16 banzo superior
        for (var i = 1; i < 8; i++) Bar(bottom[i], top[i]);          // 17–23 montantes
        for (var i = 1; i < 4; i++) Bar(top[i], bottom[i + 1]);      // 24–29 diagonais, descendo para o centro
        for (var i = 4; i < 7; i++) Bar(bottom[i], top[i + 1]);
        m.AddSupport(Support.Pinned(top[0]));
        m.AddSupport(Support.RollerZ(top[8]));
        var load = m.AddLoadCase(new LoadCase("vento"));
        for (var i = 0; i < 9; i++) load.Add(new NodalLoad(top[i], Fx: nodal[i].H, Fz: nodal[i].V));
        var r = LinearStaticAnalysis.Run(m, load);
        return Enumerable.Range(1, 29).Select(k => r.InternalForcesAt(k, 0).N).ToArray();
    }

    // Cada água em quatro partes iguais (meias nas pontas, cumeeira com as duas meias), normal à água, como no livro.
    private static (double V, double H)[] HoweNodal(double windward, double leeward, double spacing)
    {
        var water = 6 / Math.Cos(15 * Math.PI / 180) * spacing / 4;
        var (sin, cos) = (Math.Sin(15 * Math.PI / 180), Math.Cos(15 * Math.PI / 180));
        (double, double) W(double share) => (windward * water * share * cos, -windward * water * share * sin);
        (double, double) L(double share) => (leeward * water * share * cos, leeward * water * share * sin);
        var ridge = (W(0.5).Item1 + L(0.5).Item1, W(0.5).Item2 + L(0.5).Item2);
        return [W(0.5), W(1), W(1), W(1), ridge, L(1), L(1), L(1), L(0.5)];
    }

    /// <summary>
    /// Treliça Howe de 12 m de C. Calil Jr. e J. C. Molina (eds.), Coberturas em Estruturas de Madeira: Exemplos de
    /// Cálculo, PINI, 2010, cap. 2 (p. 50–55 e Tabela 2.5): galpão 12 × 29 m, pé-direito 5 m, telhado a 15°, treliças a
    /// cada 3,25 m, V0 = 35 m/s, S1 = 1, categoria IV, S3 = 0,95 (grupo 3 da de 1988; na de 2023 o 0,95 é o grupo 4). Caso VENTO 01: vento a 90°, Cpi = +0,1 (aberturas
    /// equilibradas nas faces de barlavento e sotavento), sucções −1,1·q e −0,5·q nas águas.
    /// <para>
    /// Duas conferências. Com as cargas nodais do livro, o solver do Reação reproduz a Tabela 2.5 (a carga nodal
    /// intermediária de sotavento, ilegível no livro, é 1,06 kN, deduzida das demais). Com o vento gerado pelo Reação,
    /// os esforços saem na proporção do q: o livro usa S2 = 0,80 (q = 0,434 kN/m²) e o Reação, o q na cumeeira (6,61 m,
    /// S2 = 0,791 pela fórmula, q = 0,424 kN/m²), 2,2% menor. Este exemplo pegou um erro do gerador: a altura h das
    /// tabelas era o topo do oitão (6,61 m, h/b > 1/2, sotavento −0,6); agora é o topo horizontal das paredes (5 m).
    /// </para>
    /// </summary>
    [Fact]
    public void Calil_Molina_trelica_Howe_vento_a_90_graus()
    {
        // Tabela 2.5, VENTO 01, barras 1 a 29 (kN, + tração).
        double[] book =
        [
            -26.69, -26.69, -20.85, -15.97, -13.29, -15.51, -18.21, -18.21,
            26.54, 21.15, 16.74, 12.32, 12.50, 14.49, 16.50, 18.99,
            0, -0.97, -2.13, -4.70, -0.97, -0.45, 0,
            5.92, 5.32, 5.85, 2.63, 2.43, 2.73,
        ];

        // Cargas nodais do livro (kN): extremidade e intermediário de cada água; a cumeeira soma as duas meias.
        (double V, double H)[] bookNodal =
            [(1.16, -0.31), (2.31, -0.62), (2.31, -0.62), (2.31, -0.62), (1.16 + 0.53, -0.31 + 0.14), (1.06, 0.28), (1.06, 0.28), (1.06, 0.28), (0.53, 0.14)];
        var fromBook = HoweForces(bookNodal);
        for (var k = 0; k < 29; k++) Assert.Equal(book[k], fromBook[k], 0.01 * Math.Abs(book[k]) + 0.02);

        // Vento pelo gerador: galpão inteiro em panos, treliça de meio (x = 14,5 m não importa: q não varia em planta).
        var ridge = 5 + 6 * Math.Tan(15 * Math.PI / 180);
        var model = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        model.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(29, 0, 0), P(29, 0, 5), P(0, 0, 5)]));
        model.SetLoadPanel(new LoadPanel(2, [P(0, 12, 0), P(0, 12, 5), P(29, 12, 5), P(29, 12, 0)]));
        model.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 5), P(0, 6, ridge), P(0, 12, 5), P(0, 12, 0)]));
        model.SetLoadPanel(new LoadPanel(4, [P(29, 0, 0), P(29, 12, 0), P(29, 12, 5), P(29, 6, ridge), P(29, 0, 5)]));
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0, 5), P(29, 0, 5), P(29, 6, ridge), P(0, 6, ridge)]));
        model.SetLoadPanel(new LoadPanel(6, [P(0, 6, ridge), P(29, 6, ridge), P(29, 12, 5), P(0, 12, 5)]));
        var g = WindCaseGenerator.Generate(model, Nbr6123.Edition2023, 35, 1, TerrainCategory.IV, BuildingClass.B, 4, [0.1], directions: [90]);
        Assert.Equal(0.95, Nbr6123.Edition2023.S3(4).Value, 2);
        var load = g.Cases.Single().Case;
        var e23 = Nbr6123.Edition2023;
        var q = e23.DynamicPressure(35 * 0.95 * e23.S2(TerrainCategory.IV, BuildingClass.B, ridge).Value);
        Assert.Equal(0.424, q, 3);

        // Pressão normal às águas (positivo = sucção): (1,0 + 0,1)·q e (0,4 + 0,1)·q.
        double Suction(int panel)
        {
            var pl = load.PanelLoads.Single(l => l.Panel == panel);
            var n = PlaneGeometry.Normal(model.FindLoadPanel(panel)!.Outline);
            return pl.Value * Math.Sign(n.Z);
        }

        Assert.Equal(1.1 * q, Suction(5), 3);
        Assert.Equal(0.5 * q, Suction(6), 3);
        Assert.Equal(0.48 * q / 0.4337, Suction(5), 0.005);   // livro: 0,48 e 0,22 kN/m² (arredondados) com q = 0,4337
        Assert.Equal(0.22 * q / 0.4337, Suction(6), 0.005);

        // Esforços com as cargas do Reação: os do livro na razão dos q (até 1% de folga pelo arredondamento das cargas).
        var ours = HoweForces(HoweNodal(Suction(5), Suction(6), 3.25));
        var ratio = q / 0.4337;
        for (var k = 0; k < 29; k++) Assert.Equal(book[k] * ratio, ours[k], 0.01 * Math.Abs(book[k]) + 0.03);
    }
}
