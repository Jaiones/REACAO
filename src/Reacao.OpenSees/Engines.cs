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
                        var buckling = BucklingAnalysis.Run(model, b.LoadCase, b.Modes);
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
}
