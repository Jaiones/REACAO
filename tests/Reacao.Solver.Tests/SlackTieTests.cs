using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Tirantes só de tração: X que afrouxa inteiro sob carga vertical e esticador (issue #102).</summary>
public class SlackTieTests
{
    private const double B = 4, H = 3;

    /// <summary>
    /// Quadro contraventado em X: pilares rotulados na base, viga biarticulada e duas diagonais só de tração.
    /// Sem as diagonais é um mecanismo de deslocamento lateral.
    /// </summary>
    private static StructuralModel BracedBay(double? tieArea = null)
    {
        var tie = tieArea is { } area ? Section.Plane("tirante", area, 1e-10) : PlaneSection;
        var model = StructuralModel.Plane();
        var n = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, 0, H), model.AddPlaneNode(3, B, H), model.AddPlaneNode(4, B, 0) };
        model.AddMember(Frame(1, n[0], n[1]));
        model.AddMember(Frame(2, n[1], n[2], releaseI: true, releaseJ: true));
        model.AddMember(Frame(3, n[3], n[2]));
        model.AddMember(new Member(4, n[0], n[2], tie, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(5, n[3], n[1], tie, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Pinned(n[0]));
        model.AddSupport(Support.Pinned(n[3]));
        return model;
    }

    /// <summary>
    /// Só carga vertical: os pilares encurtam, as duas diagonais afrouxam e a direção lateral fica sem carga. A
    /// resposta é a da estática (cada pilar com N = −P, sem deslocamento lateral, diagonais sem esforço); antes a
    /// análise parava com mecanismo.
    /// </summary>
    [Fact]
    public void X_de_tirantes_sob_carga_vertical_nao_e_mecanismo()
    {
        const double p = 100;
        var model = BracedBay();
        var load = new LoadCase("G").Add(new NodalLoad(model.GetNode(2), Fz: -p)).Add(new NodalLoad(model.GetNode(3), Fz: -p));
        var r = LinearStaticAnalysis.Run(model, load);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(0, r.Displacement(2).Ux, absolute: 1e-9);
        Near(-p * H / EA, r.Displacement(2).Uz);
        Near(-p, r.InternalForcesAt(1, H / 2).N);
        Assert.Equal(0, r.InternalForcesAt(4, 1).N);
        Assert.Equal(0, r.InternalForcesAt(5, 1).N);
        Near(p, r.Reaction(1).Fz);
        Assert.Contains(r.Diagnostics, d => d.Code == "BARRAS_DESLIGADAS");

        // A barra frouxa continua lá: a carga sobre ela (peso) vai para os nós e o equilíbrio fecha.
        const double w = 0.5;
        var d = Math.Sqrt(B * B + H * H);
        load.Add(new MemberUniformLoad(model.GetMember(4), LoadDirection.GlobalZ, -w)).Add(new MemberUniformLoad(model.GetMember(5), LoadDirection.GlobalZ, -w));
        r = LinearStaticAnalysis.Run(model, load);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(p + w * d, r.Reaction(1).Fz);
        Near(0, r.Displacement(2).Ux, absolute: 1e-9);
        Assert.Equal(0, r.InternalForcesAt(4, 1).N);
        Assert.Equal(0, r.InternalForcesAt(4, 1).Vz);
    }

    /// <summary>
    /// Com carga lateral H no topo, só a diagonal que estica trabalha: N = H·d/b pelo equilíbrio do nó (método dos
    /// nós; Hibbeler, Estática, 12ª ed., seção 6.2), com d a diagonal e b o vão.
    /// </summary>
    [Fact]
    public void Com_carga_lateral_trabalha_a_diagonal_tracionada()
    {
        const double p = 100, h = 10;
        var model = BracedBay();
        var load = new LoadCase("G+V").Add(new NodalLoad(model.GetNode(2), Fx: h, Fz: -p)).Add(new NodalLoad(model.GetNode(3), Fz: -p));
        var r = LinearStaticAnalysis.Run(model, load);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(h * Math.Sqrt(B * B + H * H) / B, r.InternalForcesAt(4, 1).N);
        Assert.Equal(0, r.InternalForcesAt(5, 1).N);
        Assert.True(r.Displacement(2).Ux > 0);
    }

    /// <summary>
    /// Combinações com tirantes resolvidas em sequência, cada uma reaproveitando as fatorações da anterior: com o
    /// vento no mesmo sentido o conjunto de barras desligadas se repete e nenhuma matriz é fatorada de novo; o
    /// resultado é o mesmo da resolução sozinha. Diagonal tracionada com N = H·d/b (Hibbeler, Estática, 12ª ed.,
    /// seção 6.2).
    /// </summary>
    [Fact]
    public void Combinacao_reaproveita_as_fatoracoes_da_anterior()
    {
        const double p = 100, h = 10;
        var model = BracedBay();
        var g = new LoadCase("G").Add(new NodalLoad(model.GetNode(2), Fz: -p)).Add(new NodalLoad(model.GetNode(3), Fz: -p));
        var v = new LoadCase("V").Add(new NodalLoad(model.GetNode(2), Fx: h));
        var elu1 = new LoadCombination("ELU1", new[] { (g, 1.0), (v, 1.4) });
        var elu2 = new LoadCombination("ELU2", new[] { (g, 1.4), (v, 1.0) });
        var elu3 = new LoadCombination("ELU3", new[] { (g, 1.0), (v, -1.4) });

        var first = CombinationAnalysis.RunAsSingleCase(model, elu1, previous: null);
        var (reused, factored) = (first.Active!.Factors!.Hits, first.Active.Factors.Factored);
        var alone = CombinationAnalysis.RunAsSingleCase(model, elu2);
        var chained = CombinationAnalysis.RunAsSingleCase(model, elu2, first);
        Assert.Equal(factored, chained.Active!.Factors!.Factored);
        Assert.True(chained.Active.Factors.Hits > reused);
        Near(h * Math.Sqrt(B * B + H * H) / B, chained.InternalForcesAt(4, 1).N);
        Near(alone.Displacement(2).Ux, chained.Displacement(2).Ux, relative: 1e-12);

        var reversed = CombinationAnalysis.RunAsSingleCase(model, elu3, chained);
        var reversedAlone = CombinationAnalysis.RunAsSingleCase(model, elu3);
        Near(1.4 * h * Math.Sqrt(B * B + H * H) / B, reversed.InternalForcesAt(5, 1).N);
        Assert.Equal(0, reversed.InternalForcesAt(4, 1).N);
        Near(reversedAlone.Displacement(2).Ux, reversed.Displacement(2).Ux, relative: 1e-12);
    }

    /// <summary>
    /// Sem a diagonal que resistiria (só a que comprime), a carga lateral precisa da barra frouxa: é mecanismo de
    /// verdade, e a análise continua avisando o mecanismo (não devolve o deslocamento enorme da rigidez residual).
    /// </summary>
    [Fact]
    public void Carga_que_depende_da_barra_frouxa_e_mecanismo()
    {
        var model = BracedBay();
        model.RemoveMember(4);
        var load = new LoadCase("V").Add(new NodalLoad(model.GetNode(2), Fx: 1e-3));
        var error = Assert.Throws<MechanismException>(() => { LinearStaticAnalysis.Run(model, load); });
        Assert.Equal("MECANISMO", error.GetDiagnostic().Code);
        Assert.Throws<MechanismException>(() => { PDeltaAnalysis.Run(model, load); });
    }

    /// <summary>
    /// Esticador: barra comum (1–2) e tirante só de tração (2–3) em linha, de mesma rigidez k = EA/L, entre dois
    /// apoios fixos. O tirante recebe um encurtamento imposto δ e o nó 2 uma força F para o lado do tirante. Pelo
    /// equilíbrio do nó, k·u = k·(δ − u) + F: u = (k·δ + F)/(2k) e N do tirante = (k·δ − F)/2. Enquanto F &lt; k·δ o
    /// tirante segue tracionado, embora os nós se aproximem (u &gt; 0); antes ele era desligado. Com F &gt; k·δ
    /// afrouxa e u = F/k. Vale igual para o encurtamento por temperatura.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tirante_com_esticador_fica_tracionado_ate_a_carga_vencer_a_protensao(bool byTemperature)
    {
        const double l = 2, delta = 0.002;
        var steel = new Material("aço", E) { ThermalExpansion = 1.2e-5 };
        var model = StructuralModel.Plane();
        var n = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, l, 0), model.AddPlaneNode(3, 2 * l, 0) };
        model.AddMember(new Member(1, n[0], n[1], PlaneSection, steel, MemberBehavior.Truss));
        var tie = model.AddMember(new Member(2, n[1], n[2], PlaneSection, steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Pinned(n[0]));
        model.AddSupport(Support.Pinned(n[2]));
        model.AddSupport(new Support(n[1], new[] { false, true, true, true, true, true }));
        var k = EA / l;

        LoadCase Case(double f)
        {
            var lc = new LoadCase("esticador").Add(new NodalLoad(n[1], Fx: f));
            return byTemperature
                ? lc.Add(new MemberTemperatureLoad(tie, -delta / (1.2e-5 * l)))
                : lc.Add(new MemberElongation(tie, -delta));
        }

        var taut = LinearStaticAnalysis.Run(model, Case(0.4 * k * delta));
        Near(0.7 * delta, taut.Displacement(2).Ux);
        Near(0.3 * k * delta, taut.InternalForcesAt(2, 1).N);
        Near(0.7 * k * delta, taut.InternalForcesAt(1, 1).N);

        var slack = LinearStaticAnalysis.Run(model, Case(1.5 * k * delta));
        Near(1.5 * delta, slack.Displacement(2).Ux);
        Assert.Equal(0, slack.InternalForcesAt(2, 1).N);
    }

    // ---------------------------------------------------------------- pares de contraventamento (issue #101, item 2)

    private const double TieArea = 1e-5;

    /// <summary>Rigidez lateral de uma diagonal inteira do X: k = E·A·cos²θ/d (d a diagonal, cos θ = b/d).</summary>
    private static readonly double Lateral = E * TieArea * (B / 5) * (B / 5) / 5;

    private static LoadCase Gravity(StructuralModel model, double p, double h = 0) => new LoadCase("G")
        .Add(new NodalLoad(model.GetNode(2), Fx: h, Fz: -p)).Add(new NodalLoad(model.GetNode(3), Fz: -p));

    /// <summary>
    /// Só com gravidade as duas diagonais do X comprimem. Sem par, saem as duas e a flambagem não tem rigidez
    /// lateral (comportamento de sempre). Com o par, ficam com metade da rigidez axial cada uma e o quadro tem a
    /// rigidez lateral k de uma diagonal inteira. Os pilares são biarticulados (escorados só pelo X), então o modo
    /// crítico é o de corpo rígido: pelo equilíbrio do pilar inclinado, ΣP·Δ = k·Δ·h, e com P em cada pilar
    /// P_cr = k·h/2 (solução fechada; é o modelo de barra rígida com mola de Winter para a rigidez ideal de
    /// contraventamento), bem abaixo da carga de Euler dos pilares.
    /// </summary>
    [Fact]
    public void Par_de_contraventamento_da_carga_critica_finita_so_com_gravidade()
    {
        var model = BracedBay(TieArea);
        Assert.Throws<MechanismException>(() => { BucklingAnalysis.Run(model, Gravity(model, 1)); });

        model.AddBracingPair(4, 5);
        var buckling = BucklingAnalysis.Run(model, Gravity(model, 1));
        Assert.True(Lateral * H / 2 < 0.05 * Math.PI * Math.PI * E * I / (H * H));
        Near(Lateral * H / 2, buckling.Modes[0].Factor, relative: 1e-3);
        Assert.Contains(buckling.Diagnostics, d => d.Code == "PARES_COM_MEIA_RIGIDEZ");
    }

    /// <summary>
    /// Na 1ª ordem, o par comprimido aparece com meia rigidez: sem deslocamento lateral, as duas diagonais com a
    /// mesma compressão pequena (N = (E·A/2)·ε, com ε do encurtamento medido entre os nós) e a observação própria. Com
    /// carga lateral, uma diagonal traciona, o par deixa de valer e o resultado é o mesmo de sem par.
    /// </summary>
    [Fact]
    public void Par_comprimido_fica_ativo_com_meia_rigidez_e_com_carga_lateral_nao_muda_nada()
    {
        const double p = 100;
        var model = BracedBay(TieArea);
        model.AddBracingPair(4, 5);
        var r = LinearStaticAnalysis.Run(model, Gravity(model, p));
        Assert.True(r.Equilibrium.IsSatisfied());
        // As diagonais comprimidas abrem a viga por igual (topos em sentidos opostos): não há deslocamento lateral.
        Near(0, r.Displacement(2).Ux + r.Displacement(3).Ux, absolute: 1e-12);
        var n = r.InternalForcesAt(4, 1).N;
        Near(n, r.InternalForcesAt(5, 1).N);
        var stretch = (r.Displacement(3).Ux * B + r.Displacement(3).Uz * H) / 5;   // projeção do deslocamento do topo na diagonal
        Near(E * TieArea / 2 * stretch / 5, n);
        Assert.InRange(n, -1e-3 * p, 0);
        Assert.DoesNotContain(r.Diagnostics, d => d.Code == "BARRAS_DESLIGADAS");
        Assert.Contains(r.Diagnostics, d => d.Code == "PARES_COM_MEIA_RIGIDEZ");

        var lateral = LinearStaticAnalysis.Run(model, Gravity(model, p, h: 10));
        var other = BracedBay(TieArea);
        var plain = LinearStaticAnalysis.Run(other, Gravity(other, p, h: 10));
        Assert.Equal(plain.Displacement(2).Ux, lateral.Displacement(2).Ux);
        Assert.Equal(plain.InternalForcesAt(4, 1).N, lateral.InternalForcesAt(4, 1).N);
        Assert.Equal(0, lateral.InternalForcesAt(5, 1).N);
    }

    /// <summary>
    /// 2ª ordem e modal em torno do estado de gravidade, com o par. P-Delta com carga lateral H e P = P_cr/4 em
    /// cada pilar: a carga vertical tira ΣP/h da rigidez lateral k (pilar inclinado), e o deslocamento de 1ª ordem
    /// sai amplificado por 1/(1 − ΣP/(k·h)) = 4/3. Modal com massa M em cada topo e a rigidez do caso de gravidade:
    /// ω² = (k − ΣP/h)/(2·M), oscilador de um grau de liberdade.
    /// </summary>
    [Fact]
    public void Par_na_segunda_ordem_e_na_modal()
    {
        const double h = 2, mass = 5;
        var p = Lateral * H / 8;
        var model = BracedBay(TieArea);
        model.AddBracingPair(4, 5);
        var reduced = Lateral - 2 * p / H;

        var vertical = PDeltaAnalysis.Run(model, Gravity(model, p));
        Near(0, vertical.Displacement(2).Ux + vertical.Displacement(3).Ux, absolute: 1e-12);
        // Com a carga lateral só uma diagonal trabalha, e o encurtamento δ = P·h/EA dos pilares também desloca o
        // topo (δ·tg θ, para a diagonal não encurtar): Δ₁ = H/k + δ·tg θ, amplificado por 1/(1 − ΣP/(k·h)).
        var first = h / Lateral + p * H / EA * (H / B);
        Near(first / (1 - 2 * p / (Lateral * H)), PDeltaAnalysis.Run(model, Gravity(model, p, h)).Displacement(2).Ux, relative: 5e-3);

        var modal = ModalAnalysis.Run(model, 1, new ModalOptions
        {
            MaterialMass = false,
            NodalMasses = new[] { new NodalMass(model.GetNode(2), mass), new NodalMass(model.GetNode(3), mass) },
            StiffnessCase = Gravity(model, p),
        });
        Near(Math.Sqrt(reduced / (2 * mass)), modal.Modes[0].AngularFrequency, relative: 5e-3);
    }

    /// <summary>O par só aceita duas barras de treliça de um só sentido, cada uma em um par; e passa ao modelo de análise.</summary>
    [Fact]
    public void Par_de_contraventamento_e_conferido_e_vai_para_o_modelo_de_analise()
    {
        var model = BracedBay(TieArea);
        Assert.Throws<ArgumentException>(() => model.AddBracingPair(4, 4));
        Assert.Throws<ArgumentException>(() => model.AddBracingPair(4, 99));
        Assert.Throws<ArgumentException>(() => model.AddBracingPair(1, 4));   // pilar: não é treliça de um só sentido
        model.AddBracingPair(5, 4);
        model.AddBracingPair(4, 5);                                          // o mesmo par: nada muda
        Assert.Equal(new BracingPair(4, 5), Assert.Single(model.BracingPairs));
        Assert.Equal(model.BracingPairs, Reacao.Core.Preprocessing.AnalysisModel.Build(model).Model.BracingPairs);
        Assert.True(model.RemoveBracingPair(5));
        Assert.Empty(model.BracingPairs);
    }
}
