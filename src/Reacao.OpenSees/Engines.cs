using System.Reflection;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.OpenSees;

/// <summary>
/// Motor de cálculo que gerou um resultado: nome e versão. Vai junto de todo resultado e de toda comparação
/// (ADR 0017, item 5).
/// </summary>
/// <param name="Name">"Reação" ou "OpenSees".</param>
/// <param name="Version">Versão do motor (no OpenSees, a que o próprio programa informa).</param>
/// <param name="Detail">Complemento: pacote e interpretador ("OpenSeesPy 3.8.0.0, Python 3.12.3").</param>
public sealed record EngineInfo(string Name, string Version, string? Detail = null)
{
    public const string ReacaoName = "Reação";
    public const string OpenSeesName = "OpenSees";

    /// <summary>O motor próprio, com a versão do <c>Reacao.Solver</c> em uso.</summary>
    public static EngineInfo Reacao { get; } = new(ReacaoName, SolverVersion(), ".NET " + Environment.Version);

    public override string ToString() => Detail is null ? $"{Name} {Version}" : $"{Name} {Version} ({Detail})";

    private static string SolverVersion()
    {
        var assembly = typeof(LinearStaticAnalysis).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return informational ?? assembly.GetName().Version?.ToString() ?? "0.0.0";
    }
}

/// <summary>Uma análise pedida aos motores.</summary>
public abstract record EngineAnalysis
{
    /// <summary>Nome que identifica a análise nos resultados e na comparação.</summary>
    public abstract string Name { get; }
}

/// <summary>
/// Análise estática de um caso de carga: linear ou de 2ª ordem (P-Delta). Para uma combinação em 2ª ordem, passe
/// <see cref="LoadCase.FromCombination"/>.
/// </summary>
public sealed record StaticAnalysis(LoadCase LoadCase, bool SecondOrder = false) : EngineAnalysis
{
    public override string Name => SecondOrder ? LoadCase.Name + " (P-Delta)" : LoadCase.Name;
}

/// <summary>Análise modal: número de modos e as opções de massa do <see cref="ModalAnalysis"/>.</summary>
public record ModalRequest(int Modes, ModalOptions? Options = null) : EngineAnalysis
{
    public override string Name => "Modal";
}

/// <summary>
/// Grandes deslocamentos de um caso de carga (<see cref="LargeDisplacementAnalysis"/>, formulação corrotacional) em
/// <paramref name="Steps"/> passos iguais. O resultado é o do último passo: deslocamentos, reações e, nas barras, só o
/// esforço normal (em <see cref="MemberEndForces.FxI"/> = −N e <see cref="MemberEndForces.FxJ"/> = N; os demais
/// componentes ficam nulos), porque os esforços do Reação nessa análise estão nos eixos da barra deformada.
/// <paramref name="Cables"/>: barras de treliça tratadas como cabo com catenária; o normal é o da ponta mais tracionada.
/// </summary>
public sealed record LargeDisplacementRequest(LoadCase LoadCase, int Steps = 10, IReadOnlyList<CableElement>? Cables = null) : EngineAnalysis
{
    public override string Name => LoadCase.Name + " (grandes deslocamentos)";
}

/// <summary>
/// Histórico no tempo por integração direta (<see cref="TimeHistoryAnalysis.RunDirect(StructuralModel, TimeHistoryOptions, ModalOptions?)"/>:
/// Newmark com aceleração média constante e amortecimento de Rayleigh). A massa vem de <see cref="ModalRequest.Options"/>
/// (o número de modos não é usado). O resultado é o maior valor absoluto no tempo de cada deslocamento, reação e
/// esforço nas pontas, no formato de <see cref="EngineStaticResult"/>.
/// </summary>
public sealed record TimeHistoryRequest(TimeHistoryOptions History, ModalOptions? Options = null) : ModalRequest(1, Options)
{
    public override string Name => "Histórico no tempo";
}

/// <summary>
/// Espectro de resposta sobre a modal (<see cref="ResponseSpectrumAnalysis"/>): os modos pedidos, o espectro de
/// pseudoaceleração, a direção do movimento da base, a combinação modal e o amortecimento (usado na CQC). O resultado
/// é a resposta combinada (valores positivos) de deslocamentos, reações e esforços nas pontas, no formato de
/// <see cref="EngineStaticResult"/>.
/// </summary>
public sealed record SpectrumRequest(
    int Modes,
    ResponseSpectrum Spectrum,
    GroundDirection Direction,
    ModalCombination Combination = ModalCombination.Cqc,
    double Damping = 0.05,
    ModalOptions? Options = null) : ModalRequest(Modes, Options)
{
    public override string Name => $"Espectro {Direction}";
}

/// <summary>Flambagem linear de um caso de carga.</summary>
public sealed record BucklingRequest(LoadCase LoadCase, int Modes = 1) : EngineAnalysis
{
    public override string Name => LoadCase.Name + " (flambagem)";
}

/// <summary>Resultado de uma análise estática nas grandezas, eixos e sinais do Reação (<c>docs/convencoes.md</c>).</summary>
public sealed record EngineStaticResult(
    string Analysis,
    IReadOnlyDictionary<int, NodeDisplacement> Displacements,
    IReadOnlyDictionary<int, SupportReaction> Reactions,
    IReadOnlyDictionary<int, MemberEndForces> EndForces);

/// <summary>Modo de vibração: período e forma (normalização livre: a comparação usa o MAC).</summary>
public sealed record EngineMode(int Number, double Period, IReadOnlyDictionary<int, NodeDisplacement> Shape);

/// <summary>Resultado da análise modal.</summary>
public sealed record EngineModalResult(string Analysis, IReadOnlyList<EngineMode> Modes);

/// <summary>Fatores de flambagem de um caso de carga, em ordem crescente.</summary>
public sealed record EngineBucklingResult(string Analysis, IReadOnlyList<double> Factors);

/// <summary>
/// Resultados de um motor para um pedido de análises, sempre com a identificação e a versão do motor. As listas só
/// trazem as análises que o motor concluiu; o que falhou está em <see cref="Diagnostics"/>.
/// </summary>
public sealed record EngineResults(
    EngineInfo Engine,
    IReadOnlyList<EngineStaticResult> Statics,
    IReadOnlyList<EngineModalResult> Modals,
    IReadOnlyList<EngineBucklingResult> Bucklings,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Verdadeiro quando o motor não devolveu nenhuma análise.</summary>
    public bool IsEmpty => Statics.Count + Modals.Count + Bucklings.Count == 0;

    public static EngineResults Failed(EngineInfo engine, params Diagnostic[] diagnostics) =>
        new(engine, Array.Empty<EngineStaticResult>(), Array.Empty<EngineModalResult>(), Array.Empty<EngineBucklingResult>(), diagnostics);
}

/// <summary>O motor próprio na mesma forma de resultados usada para o OpenSees, para a comparação.</summary>
public static class ReacaoEngine
{
    /// <summary>
    /// Roda as análises no <c>Reacao.Solver</c>. Uma análise que falha não derruba as outras: o erro entra em
    /// <see cref="EngineResults.Diagnostics"/> com o diagnóstico do motor.
    /// </summary>
    public static EngineResults Run(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(analyses);
        var statics = new List<EngineStaticResult>();
        var modals = new List<EngineModalResult>();
        var bucklings = new List<EngineBucklingResult>();
        var diagnostics = new List<Diagnostic>();
        foreach (var analysis in analyses)
        {
            try
            {
                switch (analysis)
                {
                    case StaticAnalysis s:
                        var r = s.SecondOrder ? PDeltaAnalysis.Run(model, s.LoadCase) : LinearStaticAnalysis.Run(model, s.LoadCase);
                        statics.Add(new EngineStaticResult(
                            s.Name,
                            r.Displacements.ToDictionary(d => d.NodeId),
                            r.Reactions.ToDictionary(x => x.NodeId),
                            r.EndForces.ToDictionary(e => e.MemberId)));
                        diagnostics.AddRange(r.Diagnostics);
                        break;
                    case LargeDisplacementRequest ld:
                        // Com cascas, o arredondamento da membrana para o resíduo perto de 1e-8 da escala das forças.
                        var last = LargeDisplacementAnalysis.Run(model, ld.LoadCase, ld.Steps, tolerance: model.Shells.Count > 0 ? 1e-7 : 1e-9, cables: ld.Cables)[^1];
                        statics.Add(new EngineStaticResult(
                            ld.Name,
                            last.Displacements,
                            last.Reactions,
                            last.Members.ToDictionary(x => x.Key, x => new MemberEndForces(x.Key, -x.Value.Axial, 0, 0, 0, 0, 0, x.Value.Axial, 0, 0, 0, 0, 0))));
                        break;
                    case TimeHistoryRequest th:
                        var history = TimeHistoryAnalysis.RunDirect(model, th.History, th.Options);
                        statics.Add(Peaks(model, th.Name, history));
                        diagnostics.AddRange(history.Diagnostics);
                        break;
                    case SpectrumRequest sr:
                        var spectrumModes = ModalAnalysis.Run(model, sr.Modes, sr.Options);
                        var spectrum = ResponseSpectrumAnalysis.Run(spectrumModes, sr.Spectrum, sr.Direction, sr.Combination, sr.Damping);
                        statics.Add(SpectrumCombination.Combine(
                            sr,
                            spectrum.ModalResponses.Select(r => (
                                (IReadOnlyDictionary<int, NodeDisplacement>)r.Displacements.ToDictionary(d => d.NodeId),
                                (IReadOnlyDictionary<int, SupportReaction>)r.Reactions.ToDictionary(x => x.NodeId),
                                (IReadOnlyDictionary<int, MemberEndForces>)r.EndForces.ToDictionary(e => e.MemberId))).ToArray(),
                            spectrumModes.Modes.Select(v => v.AngularFrequency).ToArray()));
                        diagnostics.AddRange(spectrumModes.Diagnostics);
                        break;
                    case ModalRequest m:
                        var modal = ModalAnalysis.Run(model, m.Modes, m.Options);
                        modals.Add(new EngineModalResult(m.Name, modal.Modes.Select(v => new EngineMode(v.Number, v.Period, v.Shape)).ToArray()));
                        diagnostics.AddRange(modal.Diagnostics);
                        break;
                    case BucklingRequest b:
                        // A geométrica de barra do OpenSees é a do P-Delta, só com o normal.
                        var buckling = BucklingAnalysis.RunAxialOnly(model, b.LoadCase, b.Modes);
                        bucklings.Add(new EngineBucklingResult(b.Name, buckling.Modes.Select(x => x.Factor).ToArray()));
                        diagnostics.AddRange(buckling.Diagnostics);
                        break;
                    default:
                        throw new NotSupportedException($"Análise desconhecida: {analysis.GetType().Name}.");
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException or InvalidModelException or MechanismException)
            {
                diagnostics.Add(ex.GetDiagnostic());
            }
        }

        return new EngineResults(EngineInfo.Reacao, statics, modals, bucklings, diagnostics);
    }

    /// <summary>Maior valor absoluto no tempo de cada deslocamento, reação e esforço nas pontas.</summary>
    private static EngineStaticResult Peaks(StructuralModel model, string name, TimeHistoryResult history)
    {
        var ends = new Dictionary<AnalysisResult, Dictionary<int, MemberEndForces>>(ReferenceEqualityComparer.Instance);
        MemberEndForces End(AnalysisResult r, int id) => (ends.TryGetValue(r, out var t) ? t : ends[r] = r.EndForces.ToDictionary(e => e.MemberId))[id];
        double[] Peak(params Func<AnalysisResult, double>[] quantities) => quantities.Select(history.PeakAbsolute).ToArray();
        return new EngineStaticResult(
            name,
            model.Nodes.ToDictionary(n => n.Id, n =>
            {
                var v = Peak(r => r.Displacement(n.Id).Ux, r => r.Displacement(n.Id).Uy, r => r.Displacement(n.Id).Uz, r => r.Displacement(n.Id).Rx, r => r.Displacement(n.Id).Ry, r => r.Displacement(n.Id).Rz);
                return new NodeDisplacement(n.Id, v[0], v[1], v[2], v[3], v[4], v[5]);
            }),
            model.Supports.ToDictionary(s => s.Node.Id, s =>
            {
                var id = s.Node.Id;
                var v = Peak(r => r.Reaction(id).Fx, r => r.Reaction(id).Fy, r => r.Reaction(id).Fz, r => r.Reaction(id).Mx, r => r.Reaction(id).My, r => r.Reaction(id).Mz);
                return new SupportReaction(id, v[0], v[1], v[2], v[3], v[4], v[5]);
            }),
            model.Members.ToDictionary(m => m.Id, m =>
            {
                var v = Peak(
                    r => End(r, m.Id).FxI, r => End(r, m.Id).FyI, r => End(r, m.Id).FzI, r => End(r, m.Id).MxI, r => End(r, m.Id).MyI, r => End(r, m.Id).MzI,
                    r => End(r, m.Id).FxJ, r => End(r, m.Id).FyJ, r => End(r, m.Id).FzJ, r => End(r, m.Id).MxJ, r => End(r, m.Id).MyJ, r => End(r, m.Id).MzJ);
                return new MemberEndForces(m.Id, v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11]);
            }));
    }
}
