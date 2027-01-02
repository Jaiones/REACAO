using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Carga da biblioteca (NBR 6120:2019, ADR 0297), como Cargas &gt; Biblioteca: o valor sai da tabela, nunca do assistente, e a
/// carga guarda de que item veio, para a conferência das cargas. <c>Item</c> é o identificador (reacao_biblioteca_cargas) ou o
/// nome exato. Em linha nas <c>Barras</c> (não verticais) ou por área nas <c>Lajes</c> e <c>Panos</c>; <c>Fator</c> (m) é a
/// altura da parede ou a espessura, quando a tabela dá kN/m² para viga ou kN/m³. Sem <c>Caso</c>, cria um caso da natureza do
/// item; com ele, o caso precisa ter a mesma natureza. <c>Substituir</c> tira antes a carga vertical do mesmo tipo do caso nos
/// elementos.
/// </summary>
public sealed record LibraryLoadOp(string Item, IReadOnlyList<int>? Barras = null, IReadOnlyList<int>? Lajes = null,
    IReadOnlyList<int>? Panos = null, string? Caso = null, double? Fator = null, bool Substituir = false) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (item, line, factor, key, name, on) = Check(d);
        var source = item.Source(item.NeedsFactor(line) ? factor : 1);
        var value = $"{F(source.Expected)} {(line ? "kN/m" : "kN/m²")} para baixo, {item.Name} ({item.Reference}"
            + (item.NeedsFactor(line) ? $", {F(item.Value)} {item.Unit} × {F(factor)} m" : "") + ")"
            + (Substituir ? ", no lugar da carga vertical do caso" : "");
        var where = key is null ? $"caso novo {name} ({(item.Variable ? "variável" : "permanente")})" : $"caso {name}";
        return
        [
            .. on.Members.Select(id => new ProposalChange($"{where}, barra {id}", "—", value)),
            .. on.Plates.Select(id => new ProposalChange($"{where}, laje {id}", "—", value)),
            .. on.Panels.Select(id => new ProposalChange($"{where}, pano {id}", "—", value)),
        ];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (item, line, factor, key, name, on) = Check(d);
        return LoadLibraryEdits.Apply(item, line, factor, key, name, on, Substituir);
    }

    /// <summary>O item pelo identificador ou pelo nome exato (sem acento e caixa); nulo quando não há ou há mais de um.</summary>
    public static LoadItem? Find(string? text)
    {
        var plain = ProposalNames.Plain(text ?? "");
        var byId = LoadLibrary.Nbr.FirstOrDefault(i => i.Id == text?.Trim());
        if (byId is not null || plain.Length == 0)
            return byId;
        var named = LoadLibrary.Nbr.Where(i => ProposalNames.Plain(i.Name) == plain || ProposalNames.Plain(i.Source().Name) == plain).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    private (LoadItem Item, bool Line, double Factor, int? Key, string Name, SelectionSet On) Check(ModelDocument d)
    {
        var item = Find(Item) ?? throw new ProposalException($"Item \"{Item}\" não está na biblioteca de cargas (ou o nome serve a mais de um). " +
            "Procure com reacao_biblioteca_cargas e use o identificador" + (ProposalNames.Closest(Item ?? "", LoadLibrary.Nbr.Select(i => i.Name), 3) is { Count: > 0 } near
                ? $"; parecidos: {string.Join("; ", near)}." : "."));
        var (members, plates, panels) = (Barras ?? [], Lajes ?? [], Panos ?? []);
        if (members.Count + plates.Count + panels.Count == 0)
            throw new ProposalException("Informe barras (carga em linha) ou lajes e panos (carga por área).");
        if (members.Count > 0 && plates.Count + panels.Count > 0)
            throw new ProposalException("Uma carga vai em linha nas barras ou por área nas lajes e panos: faça uma operação para cada.");
        var line = members.Count > 0;
        if (!item.Fits(line))
            throw new ProposalException(line ? $"{item.Name} é peso por volume ({item.Unit}): vai por área, com a espessura em fator."
                : $"{item.Name} é carga em linha ({item.Unit}): vai nas barras.");
        foreach (var id in members.Where(id => !d.Members.ContainsKey(id)))
            throw new ProposalException($"A barra {id} não existe.");
        foreach (var id in plates.Where(id => !d.Plates.ContainsKey(id)))
            throw new ProposalException($"A laje {id} não existe.");
        foreach (var id in panels.Where(id => !d.LoadPanels.ContainsKey(id)))
            throw new ProposalException($"O pano {id} não existe.");
        var asked = SelectionSet.Of(members: members, plates: plates, panels: panels);
        var on = LoadLibraryEdits.Targets(d, asked, line, item.Variable);
        if (on.Count < asked.Count)
            throw new ProposalException(line ? "Barra vertical não recebe carga da biblioteca: use vigas." : item.Variable
                ? "Só laje (não parede) e pano deitado recebem carga por área; pano em pé só leva carga permanente." : "Só laje (não parede) e pano recebem carga por área.");
        var factor = 1.0;
        if (item.NeedsFactor(line))
        {
            factor = Fator ?? throw new ProposalException($"{item.Name} é {F(item.Value)} {item.Unit}: informe o fator em m ({(line ? "altura da parede" : "espessura")}).");
            Finite("Fator", factor);
            if (factor <= 0)
                throw new ProposalException("O fator precisa ser positivo.");
            Small("Fator", factor, line ? 20 : 5, line ? "cm" : "mm");
        }

        var nature = item.Variable ? LoadNature.Variable : LoadNature.Permanent;
        if (string.IsNullOrWhiteSpace(Caso))
        {
            var taken = d.LoadCases.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var baseName = item.Variable ? "Sobrecarga" : "Permanente";
            return (item, line, factor, null, Enumerable.Range(1, int.MaxValue).Select(n => n == 1 ? baseName : $"{baseName} {n}").First(n => !taken.Contains(n)), on);
        }

        var c = d.LoadCases.FirstOrDefault(x => string.Equals(x.Name, Caso.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ProposalException($"Não existe o caso de carga \"{Caso}\". Deixe caso vazio para criar um, ou crie com acrescentar_caso.");
        if (c.Nature != nature || c.Imperfection is not null || c.WindOrigin is not null)
            throw new ProposalException($"{item.Name} é ação {(item.Variable ? "variável" : "permanente")} e o caso {c.Name} é {Plain(c.Nature.ToString())}: " +
                $"use um caso {(item.Variable ? "variável" : "permanente")} ({string.Join(", ", LoadAudit.CasesOf(d, nature).Select(x => x.Name).DefaultIfEmpty("nenhum; deixe caso vazio"))}).");
        return (item, line, factor, c.Key, c.Name, on);
    }
}
