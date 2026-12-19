using System.Collections.Immutable;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Os números vêm do motor (Reacao.Solver, já validado nos testes dele). Aqui se confere que a camada de resultados da
// tela lê, amostra e desenha do jeito certo, comparando com a viga biapoiada sob carga uniforme:
// momento máximo qL²/8 no meio, reações qL/2 e flecha 5qL⁴/(384EI)
// (Gere e Goodno, Mecânica dos Materiais, 7ª ed., Apêndice G, Tabela G-2, caso 1).

public class ResultsTests
{
    internal const double L = 6, Q = 10;

    /// <summary>Seção sem área de cisalhamento (viga de Euler-Bernoulli, como na fórmula da flecha).</summary>
    private static readonly Section Beam = new("Viga", 4.2e-3, 6.57e-5, 7.27e-6, 1.3e-7);

    /// <summary>Viga biapoiada de 6 m em X com 10 kN/m para baixo (caso Q) e o mesmo pela metade (caso G).</summary>
    internal static ModelDocument SimpleBeam()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), Beam, SampleModels.Steel));
        // Rótula fixa num lado e móvel no outro, com torção e giro fora do plano travados.
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var g = new LoadCase("G");
        g.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q / 2));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q));
        m.AddLoadCase(g);
        m.AddLoadCase(q);
        var d = ModelBridge.FromModel(m);
        d = PropertyEdits.AddCombination("C1", [new(d.LoadCases[0].Key, 1.0), new(d.LoadCases[1].Key, 1.0)]).Apply(d);
        d = PropertyEdits.AddCombination("C2", [new(d.LoadCases[0].Key, 1.0)]).Apply(d);
        return d;
    }

    [Fact]
    public void Runs_cases_combinations_and_the_envelope()
    {
        var set = AnalysisRunner.Run(SimpleBeam(), version: 7, cancel: TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("\n", set.Messages.Select(m => m.Text)));
        Assert.Equal(7, set.Version);
        Assert.Equal(["G", "Q", "C1", "C2", ""], set.States.Select(s => s.Name));
        Assert.Equal([ResultKind.Case, ResultKind.Case, ResultKind.Combination, ResultKind.Combination, ResultKind.Envelope],
            set.States.Select(s => s.Kind));
    }

    [Fact]
    public void Moment_extreme_is_qL2_over_8_at_midspan_and_reactions_qL_over_2()
    {
        var doc = SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);
        var q = set.States[1];
        var (max, _) = ResultSampler.Extremes(scene, q, DiagramQuantity.My)!.Value;
        Assert.Equal(Q * L * L / 8, max.Value, 6); // 45 kN·m, positivo: traciona a face de baixo
        Assert.Equal(L / 2, max.X, 9);

        var overlay = ResultSampler.Build(scene, q, 0, DiagramQuantity.None, reactions: true);
        Assert.Equal(2, overlay.Reactions.Count);
        Assert.All(overlay.Reactions, r => Assert.Equal(Q * L / 2, r.Force.Z, 6));
    }

    [Fact]
    public void Extremes_and_diagram_reach_the_peak_under_a_point_load_off_the_sampling_grid()
    {
        // Viga biapoiada com P a a = L/3 do apoio esquerdo (b = 2L/3). Pela estática: RA = P·b/L, RB = P·a/L,
        // M máx = P·a·b/L na seção da carga, cortante 2P/3 antes e −P/3 depois. L/3 não é seção da malha de L/20:
        // sem as seções de mudança do carregamento o máximo lido seria o de 0,35L (2,5 % abaixo).
        const double p = 30;
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), Beam, SampleModels.Steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var lc = new LoadCase("P");
        lc.Add(new MemberPointLoad(m.GetMember(1), LoadDirection.GlobalZ, -p, L / 3));
        m.AddLoadCase(lc);
        var doc = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("\n", set.Messages.Select(x => x.Text)));
        var scene = SceneModel.Build(doc);

        var (max, _) = ResultSampler.Extremes(scene, set.States[0], DiagramQuantity.My)!.Value;
        Assert.Equal(p * (L / 3) * (2 * L / 3) / L, max.Value, 6); // 40 kN·m
        Assert.Equal(L / 3, max.X, 6);

        var (vMax, vMin) = ResultSampler.Extremes(scene, set.States[0], DiagramQuantity.Vz)!.Value;
        Assert.Equal(2 * p / 3, vMax.Value, 6);
        Assert.Equal(-p / 3, vMin.Value, 6);

        var d = Assert.Single(ResultSampler.Build(scene, set.States[0], 0, DiagramQuantity.My, false).Diagrams);
        Assert.Contains(d.Labels, l => Math.Abs(l.Value - 40) < 1e-6);
    }

    [Fact]
    public void Extremes_and_label_reach_the_vertex_under_a_partial_distributed_load()
    {
        // Viga biapoiada com q só no trecho [0, c], c = 4 m. Pela estática (solução fechada): RA = q·c·(L − c/2)/L,
        // o cortante zera em x = RA/q = 2,667 m, entre as seções 2,4 e 2,7 da malha de L/20, e M máx = RA²/(2q) =
        // 35,556 kN·m. Lendo só a malha sairia 35,550 (a seção 2,7 m).
        const double c = 4;
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), Beam, SampleModels.Steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var lc = new LoadCase("q parcial");
        lc.Add(new MemberDistributedLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q, -Q, 0, c));
        m.AddLoadCase(lc);
        var doc = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("\n", set.Messages.Select(x => x.Text)));
        var scene = SceneModel.Build(doc);

        var ra = Q * c * (L - c / 2) / L;
        var (max, _) = ResultSampler.Extremes(scene, set.States[0], DiagramQuantity.My)!.Value;
        Assert.Equal(ra * ra / (2 * Q), max.Value, 6);
        Assert.Equal(ra / Q, max.X, 6);

        var d = Assert.Single(ResultSampler.Build(scene, set.States[0], 0, DiagramQuantity.My, false).Diagrams);
        Assert.Contains(d.Labels, l => Math.Abs(l.Value - ra * ra / (2 * Q)) < 1e-6);
    }

    [Fact]
    public void Deformed_shape_follows_the_elastic_line_and_is_scaled_for_the_screen()
    {
        var doc = SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);
        var q = set.States[1];
        var e = SampleModels.Steel.ElasticModulus;
        var i = Beam.InertiaY;
        var flecha = 5 * Q * Math.Pow(L, 4) / (384 * e * i);
        Assert.Equal(flecha, ResultSampler.MaxTranslation(scene, q), 6); // os nós ficam parados: vale a flecha no meio

        var scale = 1000.0;
        var overlay = ResultSampler.Build(scene, q, scale, DiagramQuantity.None, false);
        var line = Assert.Single(overlay.Deformed).Points;
        Assert.Equal(ResultSampler.DeformedSamples + 1, line.Count); // 21 pontos desde a escala de cores
        Assert.Equal(-flecha * scale, line[ResultSampler.DeformedSamples / 2].Z, 4); // meio do vão, para baixo
        Assert.Equal(0, line[0].Z, 9);
    }

    [Fact]
    public void Moment_is_drawn_on_the_tension_side()
    {
        var doc = SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);
        var d = Assert.Single(ResultSampler.Build(scene, set.States[1], 0, DiagramQuantity.My, false).Diagrams);
        Assert.True(d.Curve[10].Z < -1e-6); // tração embaixo: a curva fica abaixo da viga
        Assert.Contains(d.Labels, l => Math.Abs(l.Value - Q * L * L / 8) < 1e-6);
        Assert.Equal(Q * L * L / 8, d.Values[10], 6);
    }

    [Fact]
    public void Envelope_has_upper_and_lower_curves()
    {
        var doc = SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);
        var env = set.States[^1];
        var d = Assert.Single(ResultSampler.Build(scene, env, 0, DiagramQuantity.My, false).Diagrams);
        Assert.NotNull(d.Lower);
        Assert.Equal(1.5 * Q * L * L / 8, d.Values[10], 6); // C1 = G + Q
        Assert.Equal(0.5 * Q * L * L / 8, d.LowerValues![10], 6); // C2 = G
        var (max, min) = ResultSampler.Extremes(scene, env, DiagramQuantity.My)!.Value;
        Assert.Equal(1.5 * Q * L * L / 8, max.Value, 6);
        Assert.Equal(0, min.Value, 6); // nas pontas
    }

    [Fact]
    public void Envelope_reactions_show_the_minimum_too_for_uplift()
    {
        // C3 = G − 2·Q: a carga resulta para cima e o apoio arranca. A envoltória mostra compressão e arrancamento.
        var doc = SimpleBeam();
        doc = PropertyEdits.AddCombination("C3", [new(doc.LoadCases[0].Key, 1.0), new(doc.LoadCases[1].Key, -2.0)]).Apply(doc);
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);
        var env = set.States[^1];
        var overlay = ResultSampler.Build(scene, env, 0, DiagramQuantity.None, reactions: true);
        Assert.All(overlay.Reactions, r =>
        {
            Assert.Equal(1.5 * Q * L / 2, r.Force.Z, 6);
            Assert.Equal(-1.5 * Q * L / 2, r.MinForce!.Value.Z, 6); // (0,5 − 2)·Q·L/2
        });

        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(scene.Bounds, 800, 600);
        var frame = FrameBuilder.Build(scene, cam, 800, 600, new DisplayOptions { Results = overlay });
        Assert.Equal(4, frame.ReactionArrows.Count); // para cima e para baixo em cada apoio
        Assert.Contains(frame.ResultLabels, l => l.Value < 0 && l.Unit == "kN");
    }

    [Fact]
    public void Envelope_reaction_of_one_sign_writes_the_minimum_under_the_arrow()
    {
        // Envoltória de C1 = G + Q e C2 = G: os apoios só comprimem, de 1,5·qL/2 = 45 kN a 0,5·qL/2 = 15 kN
        // (reação qL/2 da viga biapoiada). Uma seta por apoio, com os dois valores escritos.
        var doc = SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);
        var overlay = ResultSampler.Build(scene, set.States[^1], 0, DiagramQuantity.None, reactions: true);
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(scene.Bounds, 800, 600);
        var frame = FrameBuilder.Build(scene, cam, 800, 600, new DisplayOptions { Results = overlay });
        Assert.Equal(2, frame.ReactionArrows.Count);
        Assert.Equal(2, frame.ResultLabels.Count(l => Math.Abs(l.Value - 1.5 * Q * L / 2) < 1e-6));
        Assert.Equal(2, frame.ResultLabels.Count(l => Math.Abs(l.Value - 0.5 * Q * L / 2) < 1e-6));
    }

    [Fact]
    public void Frame_projects_results_with_colors_by_sign()
    {
        var doc = SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(scene.Bounds, 800, 600);
        var overlay = ResultSampler.Build(scene, set.States[1], ResultSampler.AutoDeformedScale(scene, set.States[1]), DiagramQuantity.My, true);
        var frame = FrameBuilder.Build(scene, cam, 800, 600, new DisplayOptions { Results = overlay });
        Assert.Single(frame.DeformedLines);
        Assert.Equal(ResultSampler.Divisions, frame.DiagramFills.Count);
        Assert.All(frame.DiagramFills, f => Assert.True(f.Positive));
        Assert.Equal(2, frame.ReactionArrows.Count);
        Assert.All(frame.ReactionArrows, a => Assert.True(a.Head.Y < a.Tail.Y)); // reações para cima
        Assert.Contains(frame.ResultLabels, l => l.Unit == "kN·m");
    }

    [Fact]
    public void Engine_errors_become_messages_pointing_to_elements()
    {
        // Sem apoios: o verificador do núcleo barra antes de calcular.
        var free = SimpleBeam() with { Supports = ImmutableSortedDictionary<int, Support>.Empty };
        Assert.Contains(AnalysisRunner.Run(free, 1, cancel: TestContext.Current.CancellationToken).Messages,
            m => m.Code == "SEM_APOIOS" && m.Severity == MessageSeverity.Error);

        // Torção livre (rótulas nas duas pontas, sem travar Rx): o motor acusa mecanismo num nó.
        var beam = SimpleBeam();
        var doc = DrawEdits.SetSupports([1], SupportType.Pinned).Apply(DrawEdits.SetSupports([2], SupportType.RollerZ).Apply(beam));
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        Assert.True(set.HasErrors);
        Assert.False(set.HasResults);
        Assert.True(set.Messages.Any(m => m.Severity == MessageSeverity.Error && m.Entities.Count > 0),
            string.Join("\n", set.Messages.Select(m => $"{m.Code} {m.Text} [{string.Join(",", m.Entities)}]")));

        var none = SimpleBeam() with { LoadCases = [], Combinations = [] };
        Assert.Contains(AnalysisRunner.Run(none, 1, cancel: TestContext.Current.CancellationToken).Messages, m => m.Code == "SEM_CASOS");

        Assert.DoesNotContain(AnalysisRunner.Verify(SimpleBeam()), m => m.Severity == MessageSeverity.Error);
    }

    [Fact]
    public void Combination_with_tension_only_braces_is_solved_as_one_case()
    {
        // Lote C de 05/12 (ADR 0037): com barra só de tração a superposição não vale (a diagonal que ficou frouxa num
        // caso pode trabalhar na combinação). A combinação é resolvida como um caso único com as ações majoradas, e o
        // resultado tem de ser o mesmo de um caso montado à mão com essas ações. Pórtico plano 4 × 3 m em XZ, pilares
        // engastados, viga e duas diagonais em X só de tração.
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 4, 0, 0);
        m.AddNode(3, 0, 0, 3);
        m.AddNode(4, 4, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(3), SampleModels.W, SampleModels.Steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(4), SampleModels.W, SampleModels.Steel));
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), SampleModels.W, SampleModels.Steel));
        var tie = new Section("Redondo 16", 2.0e-4, 3.2e-9, 3.2e-9, 6.4e-9);
        m.AddMember(new Member(4, m.GetNode(1), m.GetNode(4), tie, SampleModels.Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        m.AddMember(new Member(5, m.GetNode(2), m.GetNode(3), tie, SampleModels.Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        m.AddSupport(Support.Fixed(m.GetNode(2)));
        m.AddSupport(new Support(m.GetNode(3), [false, true, false, true, false, true]));
        m.AddSupport(new Support(m.GetNode(4), [false, true, false, true, false, true]));
        var g = new LoadCase("G");
        g.Add(new NodalLoad(m.GetNode(3), Fz: -200));
        g.Add(new NodalLoad(m.GetNode(4), Fz: -200));
        var w = new LoadCase("W");
        w.Add(new NodalLoad(m.GetNode(3), Fx: 10));
        m.AddLoadCase(g);
        m.AddLoadCase(w);
        var d = ModelBridge.FromModel(m);
        d = PropertyEdits.AddCombination("ELU", [new(d.LoadCases[0].Key, 1.0), new(d.LoadCases[1].Key, 1.4)]).Apply(d);

        var set = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        double N(string name, int member) => set.States.Single(s => s.Name == name).State!.InternalForcesAt(member, 1).N;

        var byHand = new LoadCase("à mão");
        byHand.Add(new NodalLoad(m.GetNode(3), Fx: 14, Fz: -200));
        byHand.Add(new NodalLoad(m.GetNode(4), Fz: -200));
        var reference = Reacao.Solver.LinearStaticAnalysis.Run(m, byHand);

        Assert.Equal(reference.InternalForcesAt(4, 1).N, N("ELU", 4), 1e-6);
        Assert.Equal(reference.InternalForcesAt(5, 1).N, N("ELU", 5), 1e-6);
        Assert.Equal(0, N("G", 4), 9); // sob o peso, as duas diagonais encurtam e saem
        var superposed = N("G", 4) + 1.4 * N("W", 4);
        Assert.True(Math.Abs(superposed - N("ELU", 4)) > 0.01 * Math.Abs(superposed)); // somar daria outro número
        Assert.DoesNotContain(set.Messages, x => x.Code == "COMBINACAO_APROXIMADA");
    }
}
