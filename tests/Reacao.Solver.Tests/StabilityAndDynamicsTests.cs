using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Análise de 2ª ordem (P-Delta), flambagem linear e análise modal, contra os exemplos de verificação do SAP2000
/// (COMPUTERS AND STRUCTURES, "Analysis Verification Examples for SAP2000 and CSiBridge", 2016), exemplos de livro
/// (Cook, Malkus e Plesha, 3ª ed.; Logan, 4ª ed.) e soluções fechadas.
/// </summary>
public class StabilityAndDynamicsTests
{
    // ---------- 2ª ordem (P-Delta) ----------

    /// <summary>
    /// SAP2000, Exemplo 1-016 (Tension Stiffening Using P-Delta Analysis): tirante biapoiado de 300 in, seção de
    /// 3 in × 3 in (I = 6,75 in⁴), E = 30 000 ksi, carga de 0,002 kip/in e tração de 20,25 kip.
    /// Sem a tração: flecha de −1,04167 in e momento de 22,500 kip·in no meio. Com a tração, solução de Timoshenko
    /// (Strength of Materials, Part II, 1956, p. 43): −0,54330 in e 11,498 kip·in. O manual traz também os valores do
    /// SAP2000 por discretização: 2 barras, −0,54555 e 11,453; 4 barras, −0,54343 e 11,495; 32 barras, −0,54330 e 11,498.
    /// </summary>
    [Theory]
    [InlineData(2, -0.54555, 11.453)]
    [InlineData(4, -0.54343, 11.495)]
    [InlineData(32, -0.54330, 11.498)]
    public void SAP2000_1_016_tirante_com_enrijecimento_por_tracao(int elements, double uz, double my)
    {
        var mat = new Material("1-016", 30000);
        var sec = Section.Plane("3x3", 9, 6.75);
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, elements + 1)
            .Select(i => model.AddPlaneNode(i + 1, 300.0 * i / elements, 0)).ToArray();
        var transverse = new LoadCase("q");
        var both = new LoadCase("q + N").Add(new NodalLoad(nodes[^1], Fx: 20.25));
        for (var i = 0; i < elements; i++)
        {
            var m = model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
            transverse.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -0.002));
            both.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -0.002));
        }

        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(Support.RollerZ(nodes[^1]));
        var mid = elements / 2;
        var h = 300.0 / elements;

        var linear = LinearStaticAnalysis.Run(model, transverse);
        Near(-1.04167, linear.Displacement(mid + 1).Uz, relative: 1e-5);
        Near(22.5, linear.InternalForcesAt(mid, h).My, relative: 1e-9);

        var r = PDeltaAnalysis.Run(model, both);
        Near(uz, r.Displacement(mid + 1).Uz, relative: 2e-5);
        Near(my, r.InternalForcesAt(mid, h).My, relative: 5e-5);
        // O momento é contínuo no nó: o termo N·δ fecha o equilíbrio da barra na posição deformada.
        Near(r.InternalForcesAt(mid, h).My, r.InternalForcesAt(mid + 1, 0).My, relative: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
        Assert.Contains(r.Notes, n => n.Contains("P-Delta"));
    }

    /// <summary>
    /// Viga-coluna biapoiada com carga uniforme q e compressão P: solução fechada da equação diferencial
    /// (Timoshenko e Gere, Theory of Elastic Stability, cap. 1, viga-coluna com carga uniforme), com u = (L/2)·√(P/EI):
    /// flecha no meio = 5qL⁴/(384EI)·12(2·sec u − 2 − u²)/(5u⁴) e momento no meio = (qL²/8)·2(sec u − 1)/u².
    /// Aqui P é 60% da carga de Euler: a flecha de 1ª ordem cresce cerca de 2,5 vezes.
    /// </summary>
    [Fact]
    public void Viga_coluna_comprimida_confere_com_a_solucao_fechada()
    {
        const double l = 6, q = 4;
        const int elements = 16;
        var euler = Math.PI * Math.PI * EI / (l * l);
        var p = 0.6 * euler;
        var (model, nodes, members) = Line(elements, l, vertical: false, PlaneSection, Steel);
        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(Support.RollerZ(nodes[^1]));
        var lc = new LoadCase("q + P").Add(new NodalLoad(nodes[^1], Fx: -p));
        foreach (var m in members)
        {
            lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q));
        }

        var r = PDeltaAnalysis.Run(model, lc);

        var u = l / 2 * Math.Sqrt(p / EI);
        var sec = 1 / Math.Cos(u);
        var deflection = 5 * q * Math.Pow(l, 4) / (384 * EI) * 12 * (2 * sec - 2 - u * u) / (5 * Math.Pow(u, 4));
        var moment = q * l * l / 8 * 2 * (sec - 1) / (u * u);
        Near(-deflection, r.Displacement(elements / 2 + 1).Uz, relative: 1e-4);
        Near(moment, r.InternalForcesAt(elements / 2, l / elements).My, relative: 1e-4);
        Assert.True(r.Equilibrium.IsSatisfied());

        // Acima da carga crítica não há equilíbrio.
        var above = new LoadCase("acima").Add(new NodalLoad(nodes[^1], Fx: -1.05 * euler));
        above.Add(new MemberUniformLoad(members[0], LoadDirection.GlobalZ, -q));
        Assert.Throws<InvalidOperationException>(() => PDeltaAnalysis.Run(model, above));
    }

    /// <summary>
    /// P-Delta com barras só de tração: pórtico contraventado do Exemplo 1-012 do SAP2000 (modelo B) com carga
    /// vertical nos pilares. A diagonal comprimida continua desligada e o deslocamento lateral cresce com a
    /// compressão; sem carga vertical o resultado é o da análise de 1ª ordem (0,24142 in).
    /// </summary>
    [Fact]
    public void PDelta_aceita_barras_de_um_so_sentido()
    {
        var mat = new Material("1-012", 30000);
        var sec = Section.Plane("A = 8", 8, 0);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 120);
        var n3 = model.AddPlaneNode(3, 120, 0);
        var n4 = model.AddPlaneNode(4, 120, 120);
        Member Bar(int id, Node i, Node j, AxialLimit limit = AxialLimit.None) =>
            model.AddMember(new Member(id, i, j, sec, mat, MemberBehavior.Truss) { AxialLimit = limit });
        Bar(1, n1, n2);
        Bar(2, n3, n4);
        Bar(3, n2, n4);
        Bar(4, n1, n4, AxialLimit.TensionOnly);
        Bar(5, n3, n2, AxialLimit.TensionOnly);
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n3));

        var lateral = PDeltaAnalysis.Run(model, new LoadCase("H").Add(new NodalLoad(n2, Fx: 100)));
        // Só com a carga lateral o efeito de 2ª ordem é mínimo (as barras têm ±100 kip): 0,035% acima de 0,24142 in.
        Near(0.24142, lateral.Displacement(2).Ux, relative: 5e-4);
        Assert.Contains(lateral.Notes, n => n.Contains("Barras desligadas") && n.Contains("5"));

        // Carga vertical moderada: o encurtamento dos pilares não chega a afrouxar a diagonal tracionada.
        const double p = 50;
        var loads = new LoadCase("H + P")
            .Add(new NodalLoad(n2, Fx: 100)).Add(new NodalLoad(n2, Fz: -p)).Add(new NodalLoad(n4, Fz: -p));
        var firstOrder = LinearStaticAnalysis.Run(model, loads);
        var r = PDeltaAnalysis.Run(model, loads);
        // O encurtamento dos pilares afrouxa a diagonal e aumenta o deslocamento já na 1ª ordem; a 2ª ordem acrescenta
        // o fator k/(k − ΣP/h), com k a rigidez lateral da diagonal tracionada.
        var k = 100 / 0.24142;
        Near(k / (k - 2 * p / 120), r.Displacement(2).Ux / firstOrder.Displacement(2).Ux, relative: 3e-4);
        Assert.Contains(r.Notes, n => n.Contains("Barras desligadas"));
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Com carga pequena diante da crítica, o P-Delta volta à análise linear; e a compressão aumenta a flecha do
    /// balanço pelo fator aproximado 1/(1 − P/Pcr) (ABNT NBR 8800:2008, Anexo D, coeficiente B1 com Cm = 1).
    /// </summary>
    [Fact]
    public void PDelta_amplifica_a_flecha_do_balanco_comprimido()
    {
        const double l = 4, h = 5;
        var critical = Math.PI * Math.PI * EI / (4 * l * l);
        var (model, nodes, _) = Line(8, l, vertical: true, PlaneSection, Steel);
        model.AddSupport(Support.Fixed(nodes[0]));
        var top = nodes[^1];
        var linear = LinearStaticAnalysis.Run(model, new LoadCase("H").Add(new NodalLoad(top, Fx: h)));

        var small = PDeltaAnalysis.Run(model, new LoadCase("H + P pequeno")
            .Add(new NodalLoad(top, Fx: h)).Add(new NodalLoad(top, Fz: -1e-6 * critical)));
        Near(linear.Displacement(top.Id).Ux, small.Displacement(top.Id).Ux, relative: 1e-5);

        var p = 0.3 * critical;
        var r = PDeltaAnalysis.Run(model, new LoadCase("H + P")
            .Add(new NodalLoad(top, Fx: h)).Add(new NodalLoad(top, Fz: -p)));
        // Solução fechada (Timoshenko e Gere, cap. 1): δ = (H·L³/3EI)·3(tan u − u)/u³, com u = L·√(P/EI).
        var u = l * Math.Sqrt(p / EI);
        var exact = h * l * l * l / (3 * EI) * 3 * (Math.Tan(u) - u) / (u * u * u);
        Near(exact, r.Displacement(top.Id).Ux, relative: 1e-5);
        Near(1 / (1 - 0.3), r.Displacement(top.Id).Ux / linear.Displacement(top.Id).Ux, relative: 1e-2);
        // Momento na base: H·L + P·δ.
        Near(h * l + p * exact, Math.Abs(r.Reaction(1).My), relative: 1e-5);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// SAP2000 Verification Manual (edição de 20 exemplos), Exemplo 18 (Portal with P-delta): pórtico de 100 in × 100 in
    /// com bases engastadas, I = 1/12 in⁴, E = 29×10⁶ psi, carga de 1000 lb na viga, sem deformação axial.
    /// Solução teórica por funções de estabilidade (Livesley e Chandler, 1956) e, entre parênteses, sem P-Delta.
    /// Carga no meio: rotação do canto 0,09192 (0,08620), momento na base 4606,6 (4166,7), momento no canto
    /// 8254,0 (8333,3), empuxo 128,6 (125,0). Carga a um quarto do vão: deslocamento lateral 1,893 (1,385),
    /// rotações 0,1013 e 0,0367, momentos 2544,9 na base e 6088,6 no canto do lado da carga e 4456,9 na outra base.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SAP2000_exemplo_18_portico_com_P_Delta(bool central)
    {
        const int pieces = 4;
        var mat = new Material("aço", 29e6);
        var sec = Section.Plane("barra", 1000, 1.0 / 12);
        var model = StructuralModel.Plane();
        var id = 0;
        var memberId = 0;
        Node At(double x, double z) =>
            model.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-9 && Math.Abs(n.Z - z) < 1e-9)
            ?? model.AddPlaneNode(++id, x, z);
        var firstOfLine = new List<int>();
        Member? last = null;
        void Line(double x1, double z1, double x2, double z2, int count)
        {
            firstOfLine.Add(memberId + 1);
            for (var i = 0; i < count; i++)
            {
                var a = At(x1 + (x2 - x1) * i / count, z1 + (z2 - z1) * i / count);
                var b = At(x1 + (x2 - x1) * (i + 1) / count, z1 + (z2 - z1) * (i + 1) / count);
                last = model.AddMember(new Member(++memberId, a, b, sec, mat));
            }
        }

        Line(0, 0, 0, 100, pieces);       // pilar esquerdo: barras 1 a 4
        Line(100, 0, 100, 100, pieces);   // pilar direito: barras 5 a 8
        // Viga numa barra só, com a carga no vão (como no manual): o engastamento perfeito da carga é o de 1ª ordem,
        // que é a hipótese da solução teórica por funções de estabilidade. Dividindo a viga num nó sob a carga, o
        // Reação inclui também a amplificação do engastamento pela compressão da viga e a rotação sobe 1,2%.
        Line(0, 100, 100, 100, 1);
        model.AddSupport(Support.Fixed(At(0, 0)));
        model.AddSupport(Support.Fixed(At(100, 0)));
        var lc = new LoadCase("P").Add(new MemberPointLoad(last!, LoadDirection.GlobalZ, -1000, central ? 50 : 25));
        var left = At(0, 100).Id;
        var right = At(100, 100).Id;

        var linear = LinearStaticAnalysis.Run(model, lc);
        var second = PDeltaAnalysis.Run(model, lc);

        double BaseMoment(AnalysisResult r, int column) => Math.Abs(r.InternalForcesAt(column, 0).My);
        double TopMoment(AnalysisResult r, int column) => Math.Abs(r.InternalForcesAt(column + pieces - 1, 100.0 / pieces).My);
        if (central)
        {
            Near(0.08620, Math.Abs(linear.Displacement(left).Ry), relative: 1e-3);
            Near(4166.7, BaseMoment(linear, 1), relative: 1e-4);
            Near(8333.3, TopMoment(linear, 1), relative: 1e-4);
            Near(125.0, Math.Abs(linear.Reaction(At(0, 0).Id).Fx), relative: 1e-4);
            Near(0.09192, Math.Abs(second.Displacement(left).Ry), relative: 2e-3);
            Near(4606.6, BaseMoment(second, 1), relative: 2e-3);
            Near(8254.0, TopMoment(second, 1), relative: 2e-3);
            Near(128.6, Math.Abs(second.Reaction(At(0, 0).Id).Fx), relative: 2e-3);
        }
        else
        {
            Near(1.385, Math.Abs(linear.Displacement(left).Ux), relative: 1e-3);
            Near(0.0924, Math.Abs(linear.Displacement(left).Ry), relative: 2e-3);
            Near(1.893, Math.Abs(second.Displacement(left).Ux), relative: 5e-3);
            Near(0.1013, Math.Abs(second.Displacement(left).Ry), relative: 5e-3);
            Near(0.0367, Math.Abs(second.Displacement(right).Ry), relative: 1e-2);
            Near(2544.9, BaseMoment(second, 1), relative: 2.5e-2);
            // O SAP2000 dá 6183,6 neste momento (1,6% acima do teórico).
            Near(6088.6, TopMoment(second, 1), relative: 2.5e-2);
            Near(4456.9, BaseMoment(second, 5), relative: 2.5e-2);
        }

        Assert.True(second.Equilibrium.IsSatisfied());
    }

    // ---------- Flambagem ----------

    /// <summary>
    /// SAP2000, Exemplo 1-019 (Buckling of a Rigid Frame): pórtico de 144 in × 144 in com bases rotuladas, I = 110 in⁴,
    /// carga P no topo de cada pilar. Solução de Timoshenko e Gere (Theory of Elastic Stability, 1961, art. 2.4,
    /// p. 62–66): kl·tan(kl) = 6, kl = 1,34955282, Pcr = 280,185 kip. O cálculo manual do exemplo usa E = 29 000 ksi
    /// (o enunciado imprime 29 900). SAP2000: 280,98, 280,24 e 280,19 kip com 1, 2 e 4 elementos por barra.
    /// Só flexão: área multiplicada por 1000 para tirar a deformação axial.
    /// </summary>
    [Theory]
    [InlineData(1, 280.98)]
    [InlineData(2, 280.24)]
    [InlineData(4, 280.19)]
    public void SAP2000_1_019_flambagem_de_portico(int perObject, double load)
    {
        var mat = new Material("1-019", 29000);
        var sec = Section.Plane("W8X31", 9.12 * 1000, 110);
        var model = StructuralModel.Plane();
        var nodeId = 0;
        var memberId = 0;
        Node At(double x, double z) =>
            model.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-9 && Math.Abs(n.Z - z) < 1e-9)
            ?? model.AddPlaneNode(++nodeId, x, z);
        void Object(double x1, double z1, double x2, double z2)
        {
            for (var i = 0; i < perObject; i++)
            {
                var a = At(x1 + (x2 - x1) * i / perObject, z1 + (z2 - z1) * i / perObject);
                var b = At(x1 + (x2 - x1) * (i + 1) / perObject, z1 + (z2 - z1) * (i + 1) / perObject);
                model.AddMember(new Member(++memberId, a, b, sec, mat));
            }
        }

        Object(0, 0, 0, 144);
        Object(144, 0, 144, 144);
        Object(0, 144, 144, 144);
        model.AddSupport(Support.Pinned(At(0, 0)));
        model.AddSupport(Support.Pinned(At(144, 0)));
        var lc = new LoadCase("P").Add(new NodalLoad(At(0, 144), Fz: -1)).Add(new NodalLoad(At(144, 144), Fz: -1));

        var r = BucklingAnalysis.Run(model, lc);

        Near(load, r.Modes[0].Factor, relative: 5e-5);
        // Modo de deslocamento lateral: os dois topos andam juntos.
        Near(1.0, Math.Abs(r.Modes[0].Shape[At(0, 144).Id].Ux), relative: 1e-6);
        Near(r.Modes[0].Shape[At(0, 144).Id].Ux, r.Modes[0].Shape[At(144, 144).Id].Ux, relative: 1e-3);
        if (perObject == 4)
        {
            Near(280.185, r.Modes[0].Factor, relative: 1e-4);
        }
    }

    /// <summary>
    /// Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed., exemplo "Classical
    /// Linear Buckling" (p. 443–444, eqs. 14.5-8 a 14.5-10): coluna engastada e livre com um só elemento.
    /// Resposta: λcr = 2,4860·EI/L² (exato: π²EI/4L² = 2,4674·EI/L²) e modo com w₂ = 0,6379·L para θ₂ = 1.
    /// </summary>
    [Fact]
    public void Cook_flambagem_classica_de_coluna_engastada_com_um_elemento()
    {
        const double l = 4;
        var (model, nodes, _) = Line(1, l, vertical: false, PlaneSection, Steel);
        model.AddSupport(Support.Fixed(nodes[0]));
        var lc = new LoadCase("P").Add(new NodalLoad(nodes[1], Fx: -1));

        var r = BucklingAnalysis.Run(model, lc);

        Near(2.4860 * EI / (l * l), r.Modes[0].Factor, relative: 2e-5);
        var tip = r.Modes[0].Shape[2];
        Near(0.6379 * l, Math.Abs(tip.Uz / tip.Ry), relative: 1e-4);
    }

    /// <summary>
    /// Coeficientes de flambagem por flexão de barras isoladas: valores teóricos de K da ABNT NBR 8800:2008,
    /// Anexo E, Tabela E.1, casos (a) a (f): 0,5; 0,7; 1,0; 1,0; 2,0; 2,0. A carga crítica é π²EI/(KL)².
    /// O valor exato do caso (b) é 0,699.
    /// </summary>
    [Theory]
    [InlineData("a", 0.5)]
    [InlineData("b", 0.7)]
    [InlineData("c", 1.0)]
    [InlineData("d", 1.0)]
    [InlineData("e", 2.0)]
    [InlineData("f", 2.0)]
    public void NBR_8800_tabela_E1_coeficientes_de_flambagem_teoricos(string caseName, double k)
    {
        const double l = 5;
        var (model, nodes, _) = Line(8, l, vertical: true, PlaneSection, Steel);
        var top = nodes[^1];
        var rotationFixed = new[] { false, false, false, false, true, false };
        var translationAndRotationFixed = new[] { true, false, false, false, true, false };
        model.AddSupport(caseName is "d" or "f" ? Support.Pinned(nodes[0]) : Support.Fixed(nodes[0]));
        switch (caseName)
        {
            case "a":
                model.AddSupport(new Support(top, translationAndRotationFixed));
                break;
            case "b":
            case "d":
                model.AddSupport(Support.RollerX(top));
                break;
            case "c":
            case "f":
                model.AddSupport(new Support(top, rotationFixed));
                break;
        }

        var lc = new LoadCase("P").Add(new NodalLoad(top, Fz: -1));

        var r = BucklingAnalysis.Run(model, lc);

        var effective = Math.PI * Math.Sqrt(EI / r.Modes[0].Factor) / l;
        Near(k, effective, relative: caseName == "b" ? 2e-3 : 5e-4);
    }

    /// <summary>Carga de tração não flamba: a análise não devolve modo e explica por quê.</summary>
    [Fact]
    public void Flambagem_sem_compressao_nao_devolve_modos()
    {
        var (model, nodes, _) = Line(2, 4, vertical: false, PlaneSection, Steel);
        model.AddSupport(Support.Fixed(nodes[0]));
        var lc = new LoadCase("tração").Add(new NodalLoad(nodes[^1], Fx: 10));

        var r = BucklingAnalysis.Run(model, lc);

        Assert.Empty(r.Modes);
        Assert.Contains(r.Notes, n => n.Contains("Nenhum fator de flambagem positivo"));
    }

    // ---------- Análise modal ----------

    /// <summary>
    /// SAP2000, Exemplo 1-014 (Eigenvalue Problem): balanço de concreto de 96 in, 12 in × 18 in, E = 3600 ksi,
    /// massa específica de 2,3E-07 kip·s²/in⁴, só modos de flexão. Períodos independentes (Clough e Penzien, 1975,
    /// p. 313, massa distribuída): 0,038005; 0,025337; 0,006064; 0,004043; 0,002165 s. O SAP2000 usa massa
    /// concentrada e o manual lista os períodos por discretização; com a mesma formulação o Reação repete os valores.
    /// </summary>
    [Theory]
    [InlineData(2, new[] { 0.042333, 0.028222, 0.008218, 0.005479 })]
    [InlineData(4, new[] { 0.039090, 0.026060, 0.006651, 0.004434, 0.002511 })]
    [InlineData(6, new[] { 0.038485, 0.025657, 0.006330, 0.004220, 0.002321 })]
    [InlineData(8, new[] { 0.038273, 0.025516, 0.006214, 0.004143, 0.002254 })]
    [InlineData(10, new[] { 0.038175, 0.025450, 0.006160, 0.004107, 0.002222 })]
    [InlineData(96, new[] { 0.038003, 0.025335, 0.006065, 0.004043, 0.002166 })]
    public void SAP2000_1_014_modos_de_um_balanco_com_massa_concentrada(int elements, double[] periods)
    {
        var model = Cantilever1014(elements);

        var r = ModalAnalysis.Run(model, periods.Length, new ModalOptions { Mass = MassFormulation.Lumped });

        Assert.Equal(periods.Length, r.Modes.Count);
        for (var i = 0; i < periods.Length; i++)
        {
            Near(periods[i], r.Modes[i].Period, relative: 3e-4);
        }

        Near(2.3e-7 * 216 * 96, r.TotalMass, relative: 1e-9);
    }

    /// <summary>
    /// Mesmo balanço do Exemplo 1-014 com massa consistente e 10 barras: confere com a solução de massa distribuída
    /// (Clough e Penzien) sem precisar da malha fina que a massa concentrada pede.
    /// </summary>
    [Fact]
    public void SAP2000_1_014_massa_consistente_confere_com_a_solucao_de_massa_distribuida()
    {
        var r = ModalAnalysis.Run(Cantilever1014(10), 5);

        var expected = new[] { 0.038005, 0.025337, 0.006064, 0.004043, 0.002165 };
        for (var i = 0; i < expected.Length; i++)
        {
            Near(expected[i], r.Modes[i].Period, relative: 4e-4);
        }

        // Forma normalizada pela massa; 1º modo na direção fraca (flexão em torno de Z = deslocamento em Y).
        var tip = r.Modes[0].Shape[11];
        Assert.True(Math.Abs(tip.Uy) > 1 && Math.Abs(tip.Uz) < 1e-6 * Math.Abs(tip.Uy));
    }

    /// <summary>
    /// SAP2000, Exemplo 1-017 (Vibration of a String Under Tension): fio de 1/16 in com 100 in, tracionado com
    /// 0,5 kip; E = 30 000 ksi, massa específica 7,324E-7 kip·s²/in⁴, A = 0,00306796 in². A rigidez vem do caso de
    /// tração (P-Delta). Teoria da corda (Kreyszig, 1983, p. 506–510): 74,586; 149,17; 223,76 Hz.
    /// SAP2000 com 10 elementos (massa concentrada): 74,579; 148,93; 222,06 Hz.
    /// </summary>
    [Fact]
    public void SAP2000_1_017_corda_tracionada()
    {
        var d = 1.0 / 16;
        var mat = new Material("1-017", 30000, MassDensity: 7.324e-7);
        var sec = Section.Plane("fio", 0.00306796, Math.PI * Math.Pow(d, 4) / 64);

        ModalResult Solve(int elements, MassFormulation mass)
        {
            var (model, nodes, _) = Line(elements, 100, vertical: false, sec, mat);
            model.AddSupport(Support.Pinned(nodes[0]));
            model.AddSupport(Support.RollerZ(nodes[^1]));
            var tension = new LoadCase("tração").Add(new NodalLoad(nodes[^1], Fx: 0.5));
            return ModalAnalysis.Run(model, 3, new ModalOptions { Mass = mass, StiffnessCase = tension });
        }

        var lumped = Solve(10, MassFormulation.Lumped);
        Near(74.579, lumped.Modes[0].Frequency, relative: 2e-5);
        Near(148.93, lumped.Modes[1].Frequency, relative: 5e-5);
        Near(222.06, lumped.Modes[2].Frequency, relative: 5e-5);

        // A pequena rigidez à flexão do fio fica acima da teoria da corda pura em menos de 0,03%.
        var consistent = Solve(40, MassFormulation.Consistent);
        Near(74.586, consistent.Modes[0].Frequency, relative: 1e-4);
        Near(149.17, consistent.Modes[1].Frequency, relative: 2e-4);
        Near(223.76, consistent.Modes[2].Frequency, relative: 3e-4);
        Assert.Contains(consistent.Notes, n => n.Contains("P-Delta"));
    }

    /// <summary>
    /// SAP2000, Exemplo 1-021 (Bathe and Wilson Eigenvalue Problem): pórtico plano de 10 vãos de 20 ft e 9 andares
    /// de 10 ft, bases engastadas; E = 432 000 kip/ft², A = 3 ft², I = 1 ft⁴, massa de 3 kip·s²/ft² por comprimento.
    /// Autovalores ω² (Bathe e Wilson, 1972; Peterson, 1981): 0,589541; 5,52696; 16,5879.
    /// </summary>
    [Fact]
    public void SAP2000_1_021_portico_de_Bathe_e_Wilson()
    {
        var mat = new Material("1-021", 432000, MassDensity: 1);
        var sec = Section.Plane("típica", 3, 1);
        var model = StructuralModel.Plane();
        var grid = new Node[11, 10];
        var nodeId = 0;
        for (var i = 0; i <= 10; i++)
        {
            for (var j = 0; j <= 9; j++)
            {
                grid[i, j] = model.AddPlaneNode(++nodeId, 20.0 * i, 10.0 * j);
            }
        }

        var memberId = 0;
        for (var i = 0; i <= 10; i++)
        {
            model.AddSupport(Support.Fixed(grid[i, 0]));
            for (var j = 0; j < 9; j++)
            {
                model.AddMember(new Member(++memberId, grid[i, j], grid[i, j + 1], sec, mat));
            }
        }

        for (var j = 1; j <= 9; j++)
        {
            for (var i = 0; i < 10; i++)
            {
                model.AddMember(new Member(++memberId, grid[i, j], grid[i + 1, j], sec, mat));
            }
        }

        var r = ModalAnalysis.Run(model, 3, new ModalOptions { Mass = MassFormulation.Lumped });

        Near(0.589541, r.Modes[0].Eigenvalue, relative: 2e-6);
        Near(5.52696, r.Modes[1].Eigenvalue, relative: 2e-6);
        Near(16.5879, r.Modes[2].Eigenvalue, relative: 5e-6);
    }

    /// <summary>
    /// Logan, 4ª ed., Exemplo 16.3 (p. 665–668): barra de comprimento 2L engastada numa ponta, dois elementos,
    /// vibração axial. Com massa concentrada, λ = ω² = (2 ∓ √2)·μ, isto é, 0,60μ e 3,41μ, com μ = E/(ρL²);
    /// com massa consistente, λ₁ = 0,648μ; exato, 0,616μ. Dados do livro: E = 30×10⁶ psi, ρ = 0,00073 lb·s²/in⁴,
    /// L = 100 in, com ω₁ = 1,56×10³ rad/s e ω₂ = 3,76×10³ rad/s.
    /// </summary>
    [Fact]
    public void Logan_exemplo_16_3_frequencias_axiais_de_uma_barra()
    {
        const double e = 30e6, rho = 0.00073, l = 100;
        var mu = e / (rho * l * l);
        var mat = new Material("16.3", e, MassDensity: rho);
        var (model, nodes, _) = Line(2, 2 * l, vertical: false, Section.Plane("barra", 1, 1), mat);
        model.AddSupport(Support.Fixed(nodes[0]));
        foreach (var n in nodes.Skip(1))
        {
            // Só o deslocamento axial fica livre.
            model.AddSupport(new Support(n, new[] { false, false, true, false, true, false }));
        }

        var lumped = ModalAnalysis.Run(model, 2, new ModalOptions { Mass = MassFormulation.Lumped });
        Near((2 - Math.Sqrt(2)) * mu, lumped.Modes[0].Eigenvalue, relative: 1e-9);
        Near((2 + Math.Sqrt(2)) * mu, lumped.Modes[1].Eigenvalue, relative: 1e-9);
        // O livro arredonda λ₁ para 0,60μ antes de tirar a raiz.
        Near(1.56e3, lumped.Modes[0].AngularFrequency, relative: 6e-3);
        Near(3.76e3, lumped.Modes[1].AngularFrequency, relative: 5e-3);
        // Modo 1 do livro: d₂ = 0,7 para d₃ = 1.
        Near(0.7, lumped.Modes[0].Shape[2].Ux / lumped.Modes[0].Shape[3].Ux, relative: 1.1e-2);

        var consistent = ModalAnalysis.Run(model, 1);
        Near(0.648 * mu, consistent.Modes[0].Eigenvalue, relative: 2e-3);
    }

    /// <summary>
    /// Logan, 4ª ed., Exemplo 16.5 (p. 675–678): viga biengastada de comprimento 2L. Com dois elementos e massa
    /// concentrada, ω = (4,90/L²)·√(EI/Aρ); solução exata, ω = (5,59/L²)·√(EI/Aρ).
    /// </summary>
    [Fact]
    public void Logan_exemplo_16_5_viga_biengastada()
    {
        const double l = 2, rho = 7.85;
        var mat = new Material("16.5", E, MassDensity: rho);
        var unit = Math.Sqrt(EI / (A * rho)) / (l * l);

        ModalResult Solve(int elements, MassFormulation mass)
        {
            var (model, nodes, _) = Line(elements, 2 * l, vertical: false, PlaneSection, mat);
            model.AddSupport(Support.Fixed(nodes[0]));
            model.AddSupport(Support.Fixed(nodes[^1]));
            return ModalAnalysis.Run(model, 1, new ModalOptions { Mass = mass });
        }

        Near(Math.Sqrt(24) * unit, Solve(2, MassFormulation.Lumped).Modes[0].AngularFrequency, relative: 1e-9);
        Near(4.90 * unit, Solve(2, MassFormulation.Lumped).Modes[0].AngularFrequency, relative: 1e-3);
        Near(5.59 * unit, Solve(8, MassFormulation.Consistent).Modes[0].AngularFrequency, relative: 1e-3);
    }

    /// <summary>
    /// Logan, 4ª ed., Exemplo 16.6 (p. 678–680): balanço com L = 30 in, E = 3×10⁷ psi, I = 0,0833 in⁴, A = 1 in²,
    /// ρ = 0,00073 lb·s²/in⁴. Dois elementos com massa concentrada: ω = (3,148/L²)·√(EI/Aρ) ≈ 205 rad/s.
    /// Teoria de vigas: ω₁ = (3,516/L²)·√(EI/ρA) = 228 rad/s, ω₂ = 6,2669·ω₁ (1434 rad/s) e ω₃ = 17,5475·ω₁.
    /// </summary>
    [Fact]
    public void Logan_exemplo_16_6_balanco()
    {
        const double l = 30, e = 3e7, inertia = 0.0833, rho = 0.00073;
        var mat = new Material("16.6", e, MassDensity: rho);
        var sec = Section.Plane("16.6", 1, inertia);
        var unit = Math.Sqrt(e * inertia / rho) / (l * l);

        ModalResult Solve(int elements, MassFormulation mass)
        {
            var (model, nodes, _) = Line(elements, l, vertical: false, sec, mat);
            model.AddSupport(Support.Fixed(nodes[0]));
            foreach (var n in nodes.Skip(1))
            {
                // Só a flexão: sem o modo axial.
                model.AddSupport(Support.RollerX(n));
            }

            return ModalAnalysis.Run(model, 3, new ModalOptions { Mass = mass });
        }

        // A conta manual do livro arredonda o coeficiente (3,148); a tabela 16-3 dá 205 rad/s.
        Near(3.148 * unit, Solve(2, MassFormulation.Lumped).Modes[0].AngularFrequency, relative: 3e-3);
        Near(205, Solve(2, MassFormulation.Lumped).Modes[0].AngularFrequency, relative: 1e-3);
        var r = Solve(12, MassFormulation.Consistent);
        var first = 3.516 * unit;
        Near(first, r.Modes[0].AngularFrequency, relative: 2e-4);
        Near(6.2669 * first, r.Modes[1].AngularFrequency, relative: 2e-4);
        Near(17.5475 * first, r.Modes[2].AngularFrequency, relative: 5e-4);
        Near(228, r.Modes[0].AngularFrequency, relative: 3e-3);
        Near(1434, r.Modes[1].AngularFrequency, relative: 3e-3);
    }

    /// <summary>
    /// Sistema de um grau de liberdade: balanço sem massa própria com massa m na ponta, k = 3EI/L³ e ω = √(k/m).
    /// A massa do nó vale nas três translações; o modo axial tem ω = √(EA/(mL)).
    /// </summary>
    [Fact]
    public void Massa_no_no_reproduz_o_oscilador_de_um_grau_de_liberdade()
    {
        const double l = 3, mass = 2.5;
        var (model, nodes, _) = Line(1, l, vertical: false, PlaneSection, Steel);
        model.AddSupport(Support.Fixed(nodes[0]));

        var r = ModalAnalysis.Run(model, 5, new ModalOptions { NodalMasses = new[] { new NodalMass(nodes[1], mass) } });

        Assert.Equal(2, r.Modes.Count);
        Near(Math.Sqrt(3 * EI / (mass * l * l * l)), r.Modes[0].AngularFrequency, relative: 1e-9);
        Near(Math.Sqrt(EA / (mass * l)), r.Modes[1].AngularFrequency, relative: 1e-9);
        Near(mass, r.TotalMass, relative: 1e-12);
        Assert.Contains(r.Notes, n => n.Contains("modo(s) com massa"));
    }

    /// <summary>Sem massa específica nem massa nos nós não há análise modal.</summary>
    [Fact]
    public void Modelo_sem_massa_e_recusado()
    {
        var (model, nodes, _) = Line(2, 4, vertical: false, PlaneSection, Steel);
        model.AddSupport(Support.Fixed(nodes[0]));

        Assert.Throws<InvalidOperationException>(() => ModalAnalysis.Run(model, 1));
    }

    // ---------- Modelos ----------

    /// <summary>Barra reta do modelo plano dividida em elementos iguais, ao longo de X ou de Z.</summary>
    private static (StructuralModel Model, Node[] Nodes, Member[] Members) Line(
        int elements, double length, bool vertical, Section section, Material material)
    {
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, elements + 1)
            .Select(i => vertical
                ? model.AddPlaneNode(i + 1, 0, length * i / elements)
                : model.AddPlaneNode(i + 1, length * i / elements, 0))
            .ToArray();
        var members = Enumerable.Range(0, elements)
            .Select(i => model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, material)))
            .ToArray();
        return (model, nodes, members);
    }

    /// <summary>Balanço do Exemplo 1-014 no espaço, sem os graus de liberdade axial e de torção.</summary>
    private static StructuralModel Cantilever1014(int elements)
    {
        var mat = new Material("1-014", 3600, 0, 1500, MassDensity: 2.3e-7);
        var sec = new Section("12x18", 216, 5832, 2592, 1);
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, elements + 1)
            .Select(i => model.AddNode(i + 1, 96.0 * i / elements, 0, 0)).ToArray();
        for (var i = 0; i < elements; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        foreach (var n in nodes.Skip(1))
        {
            model.AddSupport(new Support(n, new[] { true, false, false, true, false, false }));
        }

        return model;
    }
}
