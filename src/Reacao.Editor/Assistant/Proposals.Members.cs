using Reacao.Core.Model;
using Reacao.Connections.Design;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Agrupa as <c>Barras</c> no grupo <c>Nome</c> (formato 29, ADR 0253): as barras passam a ter as propriedades da primeira
/// e mudar uma muda as outras. É a mesma edição da tela (<see cref="MemberGroupEdits.Create"/>).
/// </summary>
public sealed record MemberGroupOp(string Nome, int[] Barras) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var ids = Check(d);
        var old = d.MemberGroups.FirstOrDefault(g => g.Name == Nome.Trim());
        return [new ProposalChange($"grupo {Nome.Trim()}", old is null ? "—" : "barras " + string.Join(", ", old.Members),
            $"barras {string.Join(", ", ids)}, com as propriedades da barra {ids[0]}")];
    }

    internal override EditCommand ToEdit(ModelDocument d) => MemberGroupEdits.Create(Nome.Trim(), Check(d));

    private int[] Check(ModelDocument d)
    {
        if (string.IsNullOrWhiteSpace(Nome))
            throw new ProposalException("Falta o nome do grupo.");
        var ids = (Barras ?? []).Distinct().ToArray();
        if (ids.FirstOrDefault(id => !d.Members.ContainsKey(id)) is var missing and not 0)
            throw new ProposalException($"A barra {missing} não existe.");
        if (ids.Length < 2)
            throw new ProposalException("O grupo precisa de duas barras ou mais.");
        return ids;
    }
}

/// <summary>
/// Une as <c>Barras</c> alinhadas numa peça (formato 29, ADR 00197 e 0253), verificada como um elemento só. A cadeia e a
/// recusa (barras fora de linha, soltas ou com ramificação) são as de <see cref="PieceEdits.Check"/>; sem <c>Nome</c>, o
/// próximo livre (P1, P2, ...).
/// </summary>
public sealed record PieceOp(int[] Barras, string? Nome = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (name, chain) = Build(d);
        var old = chain.Select(id => PieceEdits.PieceOf(d, id)?.Name).OfType<string>().Distinct().ToList();
        return [new ProposalChange($"peça {name}", old.Count == 0 ? "—" : "barras em " + string.Join(", ", old), "barras " + string.Join(" → ", chain))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (name, chain) = Build(d);
        return PieceEdits.Create(name, chain);
    }

    private (string Name, IReadOnlyList<int> Chain) Build(ModelDocument d)
    {
        var ids = (Barras ?? []).Distinct().ToArray();
        if (ids.FirstOrDefault(id => !d.Members.ContainsKey(id)) is var missing and not 0)
            throw new ProposalException($"A barra {missing} não existe.");
        var (chain, problem) = PieceEdits.Check(d, ids);
        if (chain is null)
            throw new ProposalException(problem ?? "As barras não formam uma peça.");
        return (string.IsNullOrWhiteSpace(Nome) ? PieceEdits.NextName(d) : Nome.Trim(), chain);
    }
}

/// <summary>
/// Gera as ligações clássicas que faltam (ADR 0164), pelo mesmo gerador da janela de Ligações: <c>Soldada</c> ou
/// parafusada, <c>Rigida</c> ou articulada; só nos <c>Nos</c> dados (todos, se nulo); <c>Emendas</c> também gera as
/// emendas de barras alinhadas. Sai com os valores iniciais do gerador: o dimensionamento pelas combinações é na janela.
/// </summary>
public sealed record GenerateConnectionsOp(bool Soldada = false, bool Rigida = false, int[]? Nos = null, bool Emendas = false) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var made = Build(d);
        List<ProposalChange> changes = [.. made.Select(c => new ProposalChange($"ligação {c.Id} no nó {c.Node}", "—",
            $"{Kind(c)}: barra {c.SupportedMember}" + (c.SupportingMember == 0 ? "" : $" na barra {c.SupportingMember}")))];
        // O gerador põe articulada onde não há modelo rígido pronto (alma do pilar, alma da viga): a ligação reprova pelo
        // momento do cálculo. A janela de Ligações avisa (ConnectionGenerator.Mismatches); o cartão avisa antes de aprovar.
        var mismatches = ConnectionGenerator.Mismatches(ModelBridge.ToModel(d), [.. d.Connections, .. made])
            .Where(x => x.Kind == ConnectionMismatchKind.PinnedOnContinuousEnd && made.Any(c => c.Id == x.Connection)).ToList();
        if (mismatches.Count > 0)
            changes.Add(new ProposalChange("observação", "—",
                $"{mismatches.Count} ligação(ões) articulada(s) em ponta contínua no cálculo (barras {SteelCriterionOp.Ranges([.. mismatches.Select(x => x.Member).Distinct()])}): "
                + "não há modelo rígido pronto ali (alma do pilar ou da viga) e elas vão reprovar pelo momento. Confirme com o usuário: soltar essas pontas (alterar_barras com rotulas), girar o pilar para a viga chegar na mesa ou fazer a ligação rígida genérica na janela de Ligações."));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => ConnectionEdits.AddAll(Build(d));

    private IReadOnlyList<SteelConnection> Build(ModelDocument d)
    {
        if (Nos?.FirstOrDefault(n => !d.Nodes.ContainsKey(n)) is var missing and > 0)
            throw new ProposalException($"O nó {missing} não existe.");
        GeneratedConnections made;
        try
        {
            made = ConnectionGenerator.GeneratePreferred(ModelBridge.ToModel(d), new ConnectionPreference(Soldada, Rigida), splices: Emendas,
                nodes: Nos?.ToHashSet());
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            throw new ProposalException(e.Message);
        }

        return made.Connections.Count > 0 ? made.Connections
            : throw new ProposalException(Nos is null ? "Não há ligação clássica a gerar: os nós já têm ligação ou não têm viga em pilar ou viga."
                : "Não há ligação clássica a gerar nesses nós.");
    }

    internal static string Kind(SteelConnection c) => c switch
    {
        ShearPlateConnection => "chapa de cisalhamento",
        DoubleAngleConnection => "duas cantoneiras",
        EndPlateConnection => "chapa de extremidade",
        ColumnBaseConnection => "placa de base",
        SpliceConnection => "emenda",
        GenericConnection g => $"genérica com {g.Operations.Count} operações" + (g.Template is { } t ? $", modelo {t}" : ""),
        _ => "ligação",
    };
}
