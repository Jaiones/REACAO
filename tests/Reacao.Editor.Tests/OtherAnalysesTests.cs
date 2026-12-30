using System.Runtime.CompilerServices;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>P-Delta, modal e flambagem pela tela (pedido do consolidador): o runner do editor, com as configurações do projeto.</summary>
public sealed class OtherAnalysesTests
{
    private static ModelDocument Example([CallerFilePath] string here = "") => ModelBridge.FromModel(ModelFile.FromJson(File.ReadAllText(
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao")))));

    private static double MaxU(ResultState s, ModelDocument d) =>
        d.Nodes.Keys.Max(id => s.State!.Displacement(id) is var u ? Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz) : 0);

    [Fact]
    public void PDelta_solves_the_combinations_in_second_order_and_reports_the_ones_that_lose_stiffness()
    {
        var d = Example();
        var linear = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        var second = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken, secondOrder: true);

        // As que convergem saem do P-Delta: os deslocamentos mudam em relação à 1ª ordem (crescem com compressão e diminuem
        // com tração, como no vento que levanta o telhado).
        var solved = second.States.Where(s => s.Kind == ResultKind.Combination).ToList();
        Assert.NotEmpty(solved);
        foreach (var c2 in solved)
        {
            Assert.IsType<AnalysisResult>(c2.State);
            var c = linear.States.Single(s => s.Name == c2.Name);
            Assert.NotEqual(MaxU(c, d), MaxU(c2, d), 9);
        }

        // As que perdem a rigidez (o galpão de exemplo tem nós sem travamento na 2ª ordem) viram erro com o nome dela.
        var lost = linear.States.Where(s => s.Kind == ResultKind.Combination).Select(s => s.Name).Except(solved.Select(s => s.Name));
        Assert.All(lost, name => Assert.Contains(second.Messages, m => m.Severity == MessageSeverity.Error && m.Text.StartsWith(name)));
    }

    /// <summary>Com a memória apertada, o próximo caso ou combinação só entra quando o que está rodando sai.</summary>
    [Fact]
    public async Task With_tight_memory_the_next_job_waits_for_the_running_one()
    {
        var token = TestContext.Current.CancellationToken;
        var gate = new MemoryGate(() => true);
        gate.Enter();
        var second = Task.Run(gate.Enter, token);
        await Task.Delay(300, token);
        Assert.False(second.IsCompleted);
        gate.Exit();
        await second.WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.Equal(1, gate.Running);

        // Com memória sobrando, entram juntos.
        var free = new MemoryGate(() => false);
        free.Enter();
        await Task.Run(free.Enter, token).WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.Equal(2, free.Running);
    }

    /// <summary>
    /// Computador cheio por outros programas não põe o cálculo em fila se o que sobra dá para os casos rodando juntos; e,
    /// apertado de verdade, a coleta completa não se repete a cada combinação (Beachlife, 30/12: 15 s viravam mais de 10 min).
    /// </summary>
    [Fact]
    public void A_full_computer_only_queues_the_jobs_when_what_is_left_is_not_enough()
    {
        const long gb = 1L << 30;
        var (load, reserve, now, collections) = (13 * gb, 1 * gb, 0L, 0);
        var watch = new MemoryWatch(() => reserve, () => (load, 16 * gb), () => collections++, () => now);
        Assert.False(watch.Tight()); // 81% em uso, mas 3 GB livres para 1 GB
        Assert.Equal(0, collections);

        reserve = 4 * gb;
        for (var i = 0; i < 100; i++)
            Assert.True(watch.Tight());
        Assert.Equal(1, collections);
        now = MemoryWatch.CollectEvery;
        Assert.True(watch.Tight());
        Assert.Equal(2, collections);

        load = 11 * gb; // menos de 3/4 em uso
        Assert.False(watch.Tight());
    }

    [Fact]
    public void Modal_gives_one_state_per_mode_with_frequency_and_a_drawn_shape()
    {
        var d = Example();
        var set = AnalysisRunner.RunModal(d, 1, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(m => m.Text)));
        Assert.Equal(d.Analysis.Modal.Modes, set.States.Count);
        Assert.All(set.States, s => Assert.Equal(ResultKind.Mode, s.Kind));
        var f = set.States.Select(s => s.Mode!.Value).ToList();
        Assert.True(f.All(x => x > 0));
        Assert.Equal(f.OrderBy(x => x), f);
        Assert.NotNull(set.States[0].Mode!.Period);

        // A forma aparece dentro das barras (não só nos nós) e o desenho tem deformada.
        var scene = Scene.SceneModel.Build(d);
        var overlay = ResultSampler.Build(scene, set.States[0], ResultSampler.AutoDeformedScale(scene, set.States[0]), DiagramQuantity.None, false);
        Assert.NotEmpty(overlay.Deformed);
        var m = d.Members.Keys.First();
        Assert.NotNull(ResultSampler.DisplacementAt(set.States[0], m, d.Members[m].Length / 2));

        // Junta com a estática do mesmo modelo; calcular de novo troca os modos.
        var stat = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        var both = stat.Append(set).Append(set);
        Assert.Equal(stat.States.Count + set.States.Count, both.States.Count);
    }

    /// <summary>
    /// Caso sísmico gravado (7.2c): a análise modal também o calcula, com o espectro sobre os modos. O espectro de
    /// projeto é linear na resposta: o dobro da escala dá o dobro dos deslocamentos (Chopra, Dynamics of Structures,
    /// 4ª ed., seção 13.7).
    /// </summary>
    [Fact]
    public void Modal_calculates_the_saved_seismic_cases()
    {
        var d = Example();
        SeismicCase Case(string name, double scale) => new(name, new TabulatedSpectrum([0, 0.5, 2], [2, 2, 0.5], scale)) { FactorY = 0 };
        d = d with { SeismicCases = [Case("Sismo X", 1), Case("Sismo 2X", 2)] };
        var set = AnalysisRunner.RunModal(d, 1, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(m => m.Text)));
        Assert.Equal(d.Analysis.Modal.Modes + 2, set.States.Count);
        var one = set.States.Single(s => s.Name == "Sismo X");
        var two = set.States.Single(s => s.Name == "Sismo 2X");
        Assert.Equal(ResultKind.Seismic, one.Kind);
        Assert.True(MaxU(one, d) > 0);
        Assert.Equal(2 * MaxU(one, d), MaxU(two, d), 9);
        var m = d.Members.Keys.First();
        Assert.True(two.State!.InternalForcesAt(m, 0).My >= 0);

        // Calcular a modal de novo depois da estática não apaga os casos estáticos.
        var stat = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        var both = stat.Append(set).Append(set);
        Assert.Equal(stat.States.Count + set.States.Count, both.States.Count);
    }

    /// <summary>
    /// Espectro com modos de menos (NBR 15421:2006, 10.1, pede 90% da massa em cada direção do sismo): com um modo só, o
    /// programa dobra os modos sozinho até os 90% em X e diz quantos usou; sem tempo para isso, fica o aviso.
    /// </summary>
    [Fact]
    public void Seismic_case_raises_the_modes_until_the_mass_is_reached()
    {
        var d = Example();
        d = d with { SeismicCases = [new SeismicCase("Sismo X", new TabulatedSpectrum([0, 0.5, 2], [2, 2, 0.5])) { FactorY = 0 }] };
        d = d with { Analysis = d.Analysis with { Modal = d.Analysis.Modal with { Modes = 1 } } };
        double Captured(ResultSet set) => set.States.Where(s => s.Mode is not null).Sum(s => s.Mode!.MassRatio![0]);

        var set = AnalysisRunner.RunModal(d, 1, TestContext.Current.CancellationToken);
        Assert.True(Captured(set) >= AnalysisRunner.SeismicMassRatio, Captured(set).ToString());
        Assert.Contains(set.Messages, m => m.Code == "ESPECTRO_MODOS_AUMENTADOS" && m.Text.Contains("de 1 para"));
        Assert.DoesNotContain(set.Messages, m => m.Code == "ESPECTRO_MASSA_INSUFICIENTE");

        var model = ModelBridge.ToModel(d);
        var one = ModalAnalysis.Run(model, 1);
        Assert.True(one.Modes.Sum(m => m.MassRatio[0]) < AnalysisRunner.SeismicMassRatio);
        var messages = new List<ResultMessage>();
        Assert.Same(one, AnalysisRunner.MoreModesForSeismic(model, one, new ModalOptions(), messages, TestContext.Current.CancellationToken, TimeSpan.Zero));
    }

    /// <summary>
    /// Pórtico de concreto calculado com a rigidez integral (NBR 6118:2023, 15.7.3 desligada): o γz e os esforços saem
    /// contra a segurança, e o resultado avisa. Com 0,8 no pilar e 0,4 na viga, o aviso some; pórtico de aço não avisa.
    /// </summary>
    [Fact]
    public void Portico_de_concreto_sem_15_7_3_sai_com_aviso()
    {
        static ModelDocument Frame(MaterialKind kind)
        {
            var c = new Material("C25", 24_150_000, 25, 10_062_500) { Kind = kind };
            var column = new Section("P 20x50", 0.1, 0.1 * 0.25 / 12, 0.1 * 0.04 / 12, 1e-3);
            var m = new StructuralModel();
            m.AddNode(1, 0, 0, 0); m.AddNode(2, 0, 0, 3); m.AddNode(3, 5, 0, 3); m.AddNode(4, 5, 0, 0);
            m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), column, c) { Design = new MemberDesign { Role = MemberRole.Column } });
            m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), column, c) { Design = new MemberDesign { Role = MemberRole.Beam } });
            m.AddMember(new Member(3, m.GetNode(4), m.GetNode(3), column, c) { Design = new MemberDesign { Role = MemberRole.Column } });
            m.AddSupport(Support.Fixed(m.GetNode(1)));
            m.AddSupport(Support.Fixed(m.GetNode(4)));
            var w = m.AddLoadCase(new LoadCase("V"));
            w.Add(new NodalLoad(m.GetNode(2), Fx: 10));
            m.AddCombination(new LoadCombination("ELU", [(w, 1.4)]));
            return ModelBridge.FromModel(m);
        }

        const string code = "CONCRETO_SEM_NAO_LINEARIDADE_FISICA";
        var concrete = Frame(MaterialKind.CastInPlaceConcrete);
        Assert.Contains(AnalysisRunner.Run(concrete, 1, TestContext.Current.CancellationToken).Messages, m => m.Code == code && m.Severity == MessageSeverity.Warning);
        var reduced = Reacao.Editor.Editing.ConcreteSettingsEdits.SetPhysicalNonlinearity(true).Apply(concrete);
        Assert.DoesNotContain(AnalysisRunner.Run(reduced, 1, TestContext.Current.CancellationToken).Messages, m => m.Code == code);
        Assert.DoesNotContain(AnalysisRunner.Run(Frame(MaterialKind.Steel), 1, TestContext.Current.CancellationToken).Messages, m => m.Code == code);
    }

    [Fact]
    public void Buckling_uses_the_first_combination_by_default_and_gives_the_factors()
    {
        var d = Example();
        d = d with { Analysis = d.Analysis with { Buckling = d.Analysis.Buckling with { Modes = 2 } } };
        var set = AnalysisRunner.RunBuckling(d, 1, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(m => m.Text)));
        Assert.Equal(2, set.States.Count);
        Assert.All(set.States, s => Assert.True(s.Mode!.Value > 0));
        Assert.True(set.States[0].Mode!.Value <= set.States[1].Mode!.Value);
    }

    /// <summary>
    /// Pilar biapoiado de 4 m numa barra só (W 200 × 15, I = 0,9·10⁻⁶ m⁴ no eixo fraco), 10 kN no topo. Euler:
    /// P_cr = π²EI/L² = 111,0 kN, fator 11,10 (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., art. 2.1). Uma
    /// barra por lado daria 12·EI/L² (+22%); a flambagem divide sozinha em 4 trechos, avisa, e o documento não muda.
    /// </summary>
    [Fact]
    public void Buckling_divides_the_members_by_itself()
    {
        var m = new StructuralModel();
        var bottom = m.AddNode(1, 0, 0, 0);
        var top = m.AddNode(2, 0, 0, 4);
        m.AddMember(new Member(1, bottom, top, SampleModels.Wsmall, SampleModels.Steel));
        m.AddSupport(new Support(bottom, [true, true, true, false, false, true]));
        m.AddSupport(new Support(top, [true, true, false, false, false, false]));
        m.AddLoadCase(new LoadCase("N")).Add(new NodalLoad(top, Fz: -10));
        var d = ModelBridge.FromModel(m);

        var set = AnalysisRunner.RunBuckling(d, 1, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(x => x.Text)));
        var euler = Math.PI * Math.PI * 200e6 * 0.9e-6 / 16 / 10;
        Assert.Equal(euler, set.States[0].Mode!.Value, euler * 1e-3); // 4 trechos: +0,05%
        Assert.Contains(set.Messages, x => x.Code == "FLAMBAGEM_DIVISOES");
        Assert.Equal(1, d.Analysis.MemberDivisions);
    }

    /// <summary>
    /// O fator linear da casca curva é o da forma perfeita, e o ensaio fica bem abaixo dele (Cook, 3ª ed., cap. 14;
    /// Farshad, Design and Analysis of Shell Structures, cap. 13): a tela avisa na casca curva, não na placa plana nem na
    /// dobra em ângulo reto.
    /// </summary>
    [Theory]
    [InlineData("curva", true)]
    [InlineData("plana", false)]
    [InlineData("dobrada", false)]
    public void Buckling_warns_that_a_curved_shell_is_sensitive_to_imperfections(string shape, bool warns)
    {
        const int n = 8;
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 200e6 / 2.6);
        Node At(int i, int row)
        {
            var t = Math.PI / 2 * i / n;
            var (x, y) = shape switch
            {
                "curva" => (Math.Sin(t), Math.Cos(t)),
                "plana" => (t, 0.0),
                _ => i <= n / 2 ? (t, 0.0) : (Math.PI / 4, t - (Math.PI / 4)),
            };
            return m.AddNode((row * 100) + i + 1, x, y, row);
        }

        var low = Enumerable.Range(0, n + 1).Select(i => At(i, 0)).ToArray();
        var high = Enumerable.Range(0, n + 1).Select(i => At(i, 1)).ToArray();
        var load = m.AddLoadCase(new LoadCase("N"));
        for (var i = 0; i < n; i++)
            m.AddShell(new ShellElement(i + 1, low[i], low[i + 1], high[i + 1], high[i], 0.005, steel));
        foreach (var node in low)
            m.AddSupport(Support.Fixed(node));
        foreach (var node in high)
            load.Add(new NodalLoad(node, Fz: -1));

        var set = AnalysisRunner.RunBuckling(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(x => x.Text)));
        Assert.Equal(warns, set.Messages.Any(x => x.Code == "FLAMBAGEM_CASCA_CURVA" && x.Severity == MessageSeverity.Warning));
    }

    /// <summary>
    /// Pilar em balanço de 4 m numa barra só (I = 0,9·10⁻⁶ m⁴), com P = 0,8·P_cr e H = 1 kN no topo. Deslocamento exato
    /// do topo: δ = H·(tan kL − kL)/(P·k), k = √(P/EI) (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., art.
    /// 1.11). Na 2ª ordem a barra vai sozinha em 2 trechos, que ficam a menos de 1%; o documento não muda.
    /// </summary>
    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(0.0, 1.0)]
    public void Second_order_divides_the_members_by_itself(double hx, double hy)
    {
        var m = new StructuralModel();
        var bottom = m.AddNode(1, 0, 0, 0);
        var top = m.AddNode(2, 0, 0, 4);
        m.AddMember(new Member(1, bottom, top, SampleModels.Wsmall, SampleModels.Steel));
        m.AddSupport(Support.Fixed(bottom));
        var ei = 200e6 * 0.9e-6;
        var p = 0.8 * Math.PI * Math.PI * ei / (4 * 16);
        var c = m.AddLoadCase(new LoadCase("N"));
        c.Add(new NodalLoad(top, Fx: hx, Fy: hy, Fz: -p));
        m.AddCombination("ELU", (c, 1.0));
        var d = ModelBridge.FromModel(m);

        var set = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken, secondOrder: true);
        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(x => x.Text)));
        Assert.Contains(set.Messages, x => x.Code == "SEGUNDA_ORDEM_DIVISOES");
        Assert.Equal(1, d.Analysis.MemberDivisions);
        var r = Assert.IsType<AnalysisResult>(set.States.Single(s => s.Kind == ResultKind.Combination).State);
        var u = r.Displacement(2);
        var moved = Math.Max(Math.Abs(u.Ux), Math.Abs(u.Uy));
        var k = Math.Sqrt(p / ei);
        var exact = (Math.Tan(k * 4) - k * 4) / (p * k);
        // Só o eixo fraco chega perto da crítica; no forte, a 2ª ordem quase não amplifica.
        Assert.True(moved < exact * 1.01, $"{moved} > {exact}");
        if (moved > exact / 2)
            Assert.Equal(exact, moved, exact * 0.01);
        else
            Assert.True(hx == 1.0, "o eixo fraco é Y"); // registra qual direção foi conferida
    }
}

/// <summary>Forma do modo dentro da barra: Hermite pelas rotações dos nós.</summary>
public sealed class ModeShapeStateTests
{
    [Fact]
    public void A_beam_with_only_end_rotations_bends_in_the_middle()
    {
        var m = new Reacao.Core.Model.StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 4, 0, 0);
        m.AddMember(new Reacao.Core.Model.Member(1, m.GetNode(1), m.GetNode(2), SampleModels.W, SampleModels.Steel));
        // Primeiro modo da biapoiada: rotações opostas nas pontas em torno de Y (deflexão em Z).
        var shape = new Dictionary<int, NodeDisplacement> { [1] = new(1, 0, 0, 0, 0, -1, 0), [2] = new(2, 0, 0, 0, 0, 1, 0) };
        var s = new ModeShapeState(shape, m);
        var (_, _, uz) = s.At(1, 2);
        Assert.Equal(1.0, Math.Abs(uz), 9); // L/4 · θ = 4/4
        Assert.Equal(0, s.At(1, 0).Uz, 12);
    }
}
