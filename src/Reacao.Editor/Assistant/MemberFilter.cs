using System.Text.Json.Serialization;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Barras citadas por filtro em vez de números ("todas as vigas", "os pilares do eixo x = 0", "as barras acima de 90 %"):
/// a proposta troca o filtro pelos números das barras do modelo e a diferença mostra a contagem antes da aprovação. Os
/// critérios se somam (e). A função segue a do tipo de barra; a genérica vertical conta como pilar e a horizontal como viga,
/// porque os geradores nem sempre gravam a função.
/// </summary>
/// <param name="Todas">Todas as barras.</param>
/// <param name="Funcao">pilar, viga, diagonal, terca ou tirante.</param>
/// <param name="Secao">Designação da seção, como no modelo.</param>
/// <param name="Cota">Barras inteiras nesta cota (m): as vigas de um piso.</param>
/// <param name="EixoX">Barras com as duas pontas em x = valor (m).</param>
/// <param name="EixoY">Barras com as duas pontas em y = valor (m).</param>
/// <param name="AproveitamentoMin">Barras com aproveitamento a partir deste valor (1 = 100 %), pela verificação do Reação.</param>
public sealed record MemberFilter(
    [property: JsonPropertyName("todas")] bool Todas = false,
    [property: JsonPropertyName("funcao")] string? Funcao = null,
    [property: JsonPropertyName("secao")] string? Secao = null,
    [property: JsonPropertyName("cota")] double? Cota = null,
    [property: JsonPropertyName("eixoX")] double? EixoX = null,
    [property: JsonPropertyName("eixoY")] double? EixoY = null,
    [property: JsonPropertyName("aproveitamentoMin")] double? AproveitamentoMin = null)
{
    private const double Tol = 1e-6;

    /// <summary>O filtro pela palavra do engenheiro: "todas", "vigas", "pilares", "diagonais", "tercas", "tirantes".</summary>
    public static MemberFilter FromWord(string word) => ProposalNames.Plain(word) switch
    {
        "todas" or "todasasbarras" or "tudo" => new(Todas: true),
        var w when RoleOf(w) is not null => new(Funcao: w),
        _ => throw new ProposalException($"Barras \"{word}\": use os números das barras, uma palavra (todas, vigas, pilares, diagonais, tercas, tirantes) " +
            "ou um filtro {funcao, secao, cota, eixoX, eixoY, aproveitamentoMin}."),
    };

    internal static MemberRole? RoleOf(string? word) => ProposalNames.Plain(word ?? "") switch
    {
        "pilar" or "pilares" or "coluna" or "colunas" => MemberRole.Column,
        "viga" or "vigas" => MemberRole.Beam,
        "diagonal" or "diagonais" or "contraventamento" or "contraventamentos" => MemberRole.Brace,
        "terca" or "tercas" => MemberRole.Purlin,
        "tirante" or "tirantes" => MemberRole.Tie,
        _ => null,
    };

    /// <summary>A função da barra, com a genérica lida pela geometria (vertical = pilar, horizontal = viga).</summary>
    internal static bool HasRole(StructuralModel model, Member m, MemberRole want)
    {
        var role = model.EffectiveDesign(m).Role;
        if (role != MemberRole.Generic)
            return role == want;
        var dz = Math.Abs(m.End.Z - m.Start.Z);
        return (want == MemberRole.Column && dz > 0.9 * m.Length) || (want == MemberRole.Beam && dz < 0.1 * m.Length);
    }

    /// <summary>Os números das barras do documento que passam no filtro, em ordem.</summary>
    public IReadOnlyList<int> Resolve(ModelDocument d)
    {
        if (!Todas && Funcao is null && Secao is null && Cota is null && EixoX is null && EixoY is null && AproveitamentoMin is null)
            throw new ProposalException("Filtro de barras vazio: diga todas, a função, a seção, a cota, o eixo ou o aproveitamento mínimo.");
        var model = ModelBridge.ToModel(d);
        var role = Funcao is null ? (MemberRole?)null : RoleOf(Funcao) ?? throw new ProposalException(
            $"Função \"{Funcao}\" desconhecida: use pilar, viga, diagonal, terca ou tirante.");
        if (Secao is not null && d.Members.Values.All(m => m.Section.Name != Secao))
            throw new ProposalException($"Nenhuma barra tem a seção \"{Secao}\". As do modelo: {string.Join(", ", d.Members.Values.Select(m => m.Section.Name).Distinct().Order())}.");
        var ids = model.Members.Where(m =>
                (role is null || HasRole(model, m, role.Value))
                && (Secao is null || m.Section.Name == Secao)
                && (Cota is null || (Math.Abs(m.Start.Z - Cota.Value) < Tol && Math.Abs(m.End.Z - Cota.Value) < Tol))
                && (EixoX is null || (Math.Abs(m.Start.X - EixoX.Value) < Tol && Math.Abs(m.End.X - EixoX.Value) < Tol))
                && (EixoY is null || (Math.Abs(m.Start.Y - EixoY.Value) < Tol && Math.Abs(m.End.Y - EixoY.Value) < Tol)))
            .Select(m => m.Id).ToList();
        if (AproveitamentoMin is { } min)
        {
            var report = AssistantReports.Checks(d, "", limite: int.MaxValue);
            if (report.Barras.Count == 0)
                throw new ProposalException($"Filtro por aproveitamento sem verificação: {report.Aviso ?? "calcule o modelo e gere as combinações antes."}");
            var over = report.Barras.Where(b => b.Aproveitamento >= min).Select(b => b.No).ToHashSet();
            ids = ids.Where(over.Contains).ToList();
        }

        return ids.Count > 0 ? ids : throw new ProposalException($"O filtro de barras ({Describe()}) não achou nenhuma barra no modelo.");
    }

    /// <summary>O filtro em palavras, para a diferença.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (Todas) parts.Add("todas as barras");
        if (Funcao is not null) parts.Add($"função {Funcao}");
        if (Secao is not null) parts.Add($"seção {Secao}");
        if (Cota is { } z) parts.Add($"na cota {z.ToString(System.Globalization.CultureInfo.InvariantCulture)} m");
        if (EixoX is { } x) parts.Add($"no eixo x = {x.ToString(System.Globalization.CultureInfo.InvariantCulture)} m");
        if (EixoY is { } y) parts.Add($"no eixo y = {y.ToString(System.Globalization.CultureInfo.InvariantCulture)} m");
        if (AproveitamentoMin is { } a) parts.Add($"aproveitamento a partir de {a.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        return string.Join(", ", parts);
    }
}

/// <summary>
/// Lista de barras que veio de um filtro: vazia até a proposta trocar o filtro pelos números (<see cref="Proposal.Create"/>),
/// que guarda o filtro para a linha da diferença. Gravada, é só a lista de números.
/// </summary>
public sealed class MemberSelection : List<int>
{
    public MemberSelection(MemberFilter filter, IEnumerable<int>? ids = null) : base(ids ?? [])
    {
        Filter = filter;
        Resolved = ids is not null;
    }

    public MemberFilter Filter { get; }

    public bool Resolved { get; }
}
