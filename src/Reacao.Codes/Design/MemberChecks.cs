using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>Norma de dimensionamento usada numa barra.</summary>
public enum SteelDesignCode
{
    /// <summary>ABNT NBR 8800:2024, perfis laminados e soldados.</summary>
    Nbr8800,

    /// <summary>ABNT NBR 14762:2010, perfis formados a frio.</summary>
    Nbr14762,
}

/// <summary>Situação de uma barra ou de uma verificação depois do dimensionamento.</summary>
public enum CheckStatus
{
    /// <summary>Todas as verificações atendem (aproveitamento até 1).</summary>
    Ok,

    /// <summary>Alguma verificação não atende (aproveitamento acima de 1).</summary>
    Fails,

    /// <summary>
    /// Não verificada: barra fora do dimensionamento (<see cref="MemberDesign.ExcludeFromDesign"/>), seção ou material
    /// que a norma não cobre, ou caso que a função da norma recusa. O motivo vai em <see cref="MemberCheckResult.Notes"/>.
    /// </summary>
    NotChecked,
}

/// <summary>
/// Esforços internos numa seção da barra, em kN e m, com a convenção do núcleo (<c>docs/convencoes.md</c>):
/// N positivo = tração; My positivo traciona a face −z local; Mz positivo traciona a face −y local.
/// </summary>
/// <param name="X">Posição ao longo da barra a partir do nó inicial (m).</param>
public sealed record SectionForces(double X, double N, double Vy, double Vz, double T, double My, double Mz)
{
    /// <summary>Todos os esforços nulos (por exemplo, tirante desligado na compressão).</summary>
    public bool IsZero => N == 0 && Vy == 0 && Vz == 0 && T == 0 && My == 0 && Mz == 0;
}

/// <summary>Combinação de que vêm os esforços.</summary>
/// <param name="Name">Nome da combinação, como no modelo.</param>
/// <param name="Ultimate">Verdadeiro para estado-limite último; falso para serviço (flechas).</param>
public sealed record DesignCombination(string Name, bool Ultimate);

/// <summary>
/// Esforços solicitantes vindos da análise. A interface monta esta fonte a partir do resultado do motor (já com os
/// efeitos de segunda ordem quando o motor os calcula); a norma não depende do motor.
/// </summary>
public interface IDesignForces
{
    /// <summary>Combinações disponíveis.</summary>
    IReadOnlyList<DesignCombination> Combinations { get; }

    /// <summary>
    /// Esforços da barra na combinação, nas seções que o motor escolheu (pontas, meio e onde o carregamento muda),
    /// ordenados por <see cref="SectionForces.X"/>.
    /// </summary>
    IReadOnlyList<SectionForces> Stations(int memberId, string combination);

    /// <summary>
    /// Flecha da barra (m) na combinação de serviço, medida em relação à reta entre as pontas (ou entre as pontas do
    /// grupo de flecha); nula quando a fonte não tem deslocamentos.
    /// </summary>
    double? Deflection(int memberId, string combination) => null;

    /// <summary>Esforços de 2ª ordem (P-Delta nas combinações); falso na análise linear; nulo quando a fonte não diz.</summary>
    bool? SecondOrder => null;

    /// <summary>
    /// Flecha imediata da barra na combinação de serviço com a grelha inteira recalculada pela rigidez fissurada das vigas de
    /// concreto de <paramref name="document"/>, até convergir; nula quando a fonte não faz essa conta.
    /// </summary>
    CrackedDeflection? CrackedDeflection(StructuralModel document, int memberId, string combination) => null;

    /// <summary>
    /// Pior B_2 das combinações últimas e a classe de deslocabilidade (NBR 8800:2024, 4.10.4), na análise linear; nulo
    /// sem pavimentos ou sem a informação. B_2 infinito: recusado em alguma combinação (instável em 1ª ordem).
    /// </summary>
    (double B2, Reacao.Codes.Stability.SwayClass Class)? Displaceability => null;

    /// <summary>
    /// A mesma flecha de <see cref="Deflection"/> separada nos eixos locais da barra: a maior componente em z (vertical
    /// na viga em pé) e a maior em y (horizontal); nula quando a fonte não separa.
    /// </summary>
    (double Z, double Y)? DeflectionLocal(int memberId, string combination) => null;

    /// <summary>
    /// Vão da flecha sobre o comprimento da barra (ou da peça, ou do grupo): 2 no balanço, em que <see cref="Deflection"/> é
    /// o deslocamento da ponta livre em relação à outra ponta; 1 nos demais.
    /// </summary>
    double DeflectionSpanFactor(int memberId) => 1;

    /// <summary>
    /// O cálculo de onde vêm os esforços: duas fontes com o mesmo cálculo dão os mesmos números, e o detalhamento feito com uma
    /// vale para a outra. Sem um cálculo por trás, a própria fonte.
    /// </summary>
    object Analysis => this;

    /// <summary>
    /// Esforços do pilar 1 na fundação, nos eixos a e b dela, como na verificação dela; nulo quando a fonte não tem reações de apoio.
    /// </summary>
    IReadOnlyList<Concrete.Foundations.FoundationLoad>? FoundationLoads(Reacao.Core.Model.StructuralModel model, Reacao.Core.Model.Foundation foundation) => null;

    /// <summary>
    /// Barras do vão em que <see cref="Deflection"/> é medida, em ordem de uma ponta à outra, com o comprimento de cada uma e se
    /// ela anda no sentido do vão; nulo quando a fonte não diz (vale a barra sozinha).
    /// </summary>
    IReadOnlyList<(int Member, double Length, bool Along)>? DeflectionSpan(int memberId) => null;

    /// <summary>
    /// I_ef/I_a já posto na rigidez da viga mista pela análise (1 = perfil sozinho): a flecha lida vezes ele é a do perfil
    /// sozinho, que a verificação passa para a inércia de longa duração.
    /// </summary>
    double CompositeStiffness(int memberId) => 1;

    /// <summary>A flecha de <see cref="DeflectionLocal"/> num caso de carga; nula quando a fonte não tem os casos.</summary>
    (double Z, double Y)? CaseDeflectionLocal(int memberId, string loadCase) => null;

    /// <summary>Deslocamento do nó (m, eixos globais) na combinação; nulo quando a fonte não tem deslocamentos.</summary>
    (double X, double Y, double Z)? NodeDisplacement(int nodeId, string combination) => null;

    /// <summary>Deslocamento do nó (m, eixos globais) num caso de carga; nulo quando a fonte não tem os casos.</summary>
    (double X, double Y, double Z)? CaseNodeDisplacement(int nodeId, string loadCase) => null;

    /// <summary>
    /// Esforços da barra num caso de carga (não numa combinação) numa posição qualquer (m), para a faixa de variação de
    /// tensões da fadiga; nulo quando a fonte não tem os casos.
    /// </summary>
    SectionForces? CaseForcesAt(int memberId, string loadCase, double x) => null;

    /// <summary>
    /// Esforços da barra na combinação numa posição qualquer (m, a partir do nó inicial), para os pontos a um quarto,
    /// meio e três quartos de cada trecho destravado no Cb; nulo quando a fonte só tem as seções de
    /// <see cref="Stations"/> (aí o Cb fica 1).
    /// </summary>
    SectionForces? ForcesAt(int memberId, string combination, double x) => null;

    /// <summary>
    /// Os mesmos esforços com a viga alavanca da fundação na altura dada (m), para experimentar sem calcular tudo de novo; nulo quando a
    /// fonte não sabe refazer a parcela dela.
    /// </summary>
    IDesignForces? WithLeverHeight(int foundation, double height) => null;
}

/// <summary>
/// Uma verificação de uma barra: o pior caso entre as combinações e seções, com a trilha de cálculo (ADR 0019).
/// </summary>
/// <param name="Id">Identificador estável, para a interface filtrar e traduzir (por exemplo <c>nbr8800.compressao</c>).</param>
/// <param name="Title">Título curto em PT-BR (por exemplo "Compressão").</param>
/// <param name="Reference">Item da norma.</param>
/// <param name="Combination">Combinação que governa.</param>
/// <param name="X">Seção que governa (m, a partir do nó inicial).</param>
/// <param name="Utilization">Aproveitamento: solicitante sobre resistente (atende até 1).</param>
/// <param name="Trail">Trilha de cálculo da seção que governa.</param>
public sealed record MemberCheck(
    string Id,
    string Title,
    NormReference Reference,
    string Combination,
    double X,
    double Utilization,
    CalcStep Trail)
{
    /// <summary>Atende quando o aproveitamento não passa de 1.</summary>
    public bool Ok => Utilization <= 1.0;

    /// <summary>Esforços da seção que governa, para o bloco "onde:" da ficha (<see cref="CheckSheet"/>); nulo quando não há.</summary>
    public SectionForces? Forces { get; init; }
}

/// <summary>Resultado do dimensionamento de uma barra.</summary>
/// <param name="MemberId">Número da barra.</param>
/// <param name="Code">Norma usada; nula quando a barra não foi verificada por nenhuma.</param>
/// <param name="Checks">Verificações feitas, na ordem da norma.</param>
/// <param name="Notes">Avisos, hipóteses e motivos de recusa, com o item da norma quando há.</param>
public sealed record MemberCheckResult(
    int MemberId,
    SteelDesignCode? Code,
    IReadOnlyList<MemberCheck> Checks,
    IReadOnlyList<CriteriaIssue> Notes)
{
    /// <summary>Verificação de maior aproveitamento; nula quando não há verificações.</summary>
    public MemberCheck? Governing => Checks.MaxBy(c => c.Utilization);

    /// <summary>Maior aproveitamento (0 quando não há verificações), para colorir a barra.</summary>
    public double Utilization => Governing?.Utilization ?? 0.0;

    /// <summary>Situação: não verificada sem verificações ou com erro nas notas; senão pelo maior aproveitamento.</summary>
    public CheckStatus Status =>
        Checks.Count == 0 || Notes.Any(n => n.Kind == CriteriaIssueKind.Error) ? CheckStatus.NotChecked
        : Utilization <= 1.0 ? CheckStatus.Ok
        : CheckStatus.Fails;
}

/// <summary>
/// Fachada única do dimensionamento de barras (roteiro 4.1a): dado o modelo, as propriedades de projeto de cada barra
/// (<see cref="Member.Design"/>) e os esforços da análise, devolve as verificações de cada barra pela NBR 8800 ou pela
/// NBR 14762, com aproveitamento e trilha. A norma de cada barra sai do perfil (laminado/soldado ou formado a frio).
/// Algumas contas (faixas finitas) levam segundos por seção: a interface chama em segundo plano.
/// </summary>
public interface IMemberDesigner
{
    /// <summary>Verifica as barras pedidas (todas quando <paramref name="memberIds"/> é nulo).</summary>
    /// <param name="memberChecked">Chamado a cada barra pronta, de várias threads ao mesmo tempo.</param>
    IReadOnlyList<MemberCheckResult> Check(
        StructuralModel model,
        IDesignForces forces,
        IReadOnlyCollection<int>? memberIds = null,
        CancellationToken cancellationToken = default,
        Action? memberChecked = null);
}

/// <summary>Percurso comum das fachadas: as barras não dependem umas das outras e são verificadas em paralelo.</summary>
internal static class MemberChecksRunner
{
    /// <summary>
    /// Verifica as barras pedidas (todas quando <paramref name="memberIds"/> é nulo) e devolve na ordem do número. Com
    /// <paramref name="turn"/>, as de menor vez saem primeiro: a conta de umas usa a de outras, e uma thread não fica esperando a outra.
    /// </summary>
    public static IReadOnlyList<MemberCheckResult> Each(
        StructuralModel model, IReadOnlyCollection<int>? memberIds, CancellationToken cancellationToken, Action? memberChecked, Func<Member, MemberCheckResult> check,
        Func<Member, double>? turn = null)
    {
        var wanted = memberIds?.ToHashSet();
        try
        {
            // Uma barra por vez para cada thread: barras vizinhas custam parecido, e repartir a lista em faixas iguais deixava
            // uma thread com todas as demoradas.
            var members = model.Members.Where(m => wanted is null || wanted.Contains(m.Id)).OrderBy(m => turn?.Invoke(m) ?? 0).ThenBy(m => m.Id).ToList();
            return System.Collections.Concurrent.Partitioner.Create(members, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering)
                .AsParallel().AsOrdered().WithCancellation(cancellationToken).Select(m =>
                {
                    var result = PendingChecks.WithCoarseSlab(model, m, PendingChecks.WithWebOpenings(m, check(m)));
                    memberChecked?.Invoke();
                    return result;
                }).AsSequential().OrderBy(r => r.MemberId).ToList();
        }
        catch (AggregateException e)
        {
            // A falha sai como sairia do cálculo barra a barra.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerExceptions[0]);
            throw;
        }
    }
}

/// <summary>Flecha imediata da grelha fissurada (m), voltas do cálculo, se convergiu e a maior mudança de rigidez na última volta.</summary>
public sealed record CrackedDeflection(double Value, int Iterations, bool Converged, double Change);
