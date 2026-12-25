using Reacao.Codes.Timber;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Critérios de madeira da NBR 7190-1:2022 nas <c>Barras</c> (ADR 0202): <c>Carregamento</c> 1 a 5 (permanente a
/// instantânea), <c>Umidade</c> 1 a 4 e <c>Colada</c> (MLC). Vão como ajuste próprio de cada barra (chaves
/// <see cref="TimberCriteriaKeys"/>), sobre o critério "Madeira, tipo" dela, que é criado e ligado como na tela quando
/// falta. O que vier nulo fica como está. Quem usa é o <see cref="TimberMemberDesigner"/>.
/// </summary>
public sealed record TimberCriterionOp(IReadOnlyList<int> Barras, int? Carregamento = null, int? Umidade = null, bool? Colada = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var after = Apply(d);
        var before = ModelBridge.ToModel(d);
        var next = ModelBridge.ToModel(after);
        return [.. Barras.Distinct().Select(id => new ProposalChange($"barra {id}, critérios de madeira",
            Text(TimberCriteria.For(before, before.GetMember(id))), Text(TimberCriteria.For(next, next.GetMember(id)))))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        Apply(d);
        return new EditCommand("edit.timberCriteria", Apply, Barras.Distinct().Count());
    }

    private static string Text(TimberCriteria c) =>
        $"carregamento {(int)c.Load + 1}, umidade {c.Moisture}, {(c.Product == TimberProduct.Glued ? "colada" : "serrada")}";

    private ModelDocument Apply(ModelDocument d)
    {
        var ids = (Barras ?? []).Distinct().ToList();
        if (ids.Count == 0)
            throw new ProposalException("Informe as barras de madeira.");
        foreach (var id in ids)
        {
            if (!d.Members.TryGetValue(id, out var m))
                throw new ProposalException($"A barra {id} não existe.");
            if (m.Material.Kind != MaterialKind.Timber)
                throw new ProposalException($"A barra {id} não é de madeira.");
        }

        var options = new Dictionary<string, string>();
        if (Carregamento is { } l) options[TimberCriteriaKeys.LoadClass] = l.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Umidade is { } u) options[TimberCriteriaKeys.MoistureClass] = u.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Colada is { } g) options[TimberCriteriaKeys.Glued] = g ? "true" : "false";
        if (options.Count == 0)
            throw new ProposalException("Informe carregamento, umidade ou colada.");
        try
        {
            TimberCriteria.FromOptions(options);
        }
        catch (FormatException e)
        {
            throw new ProposalException(e.Message);
        }

        var next = CriterionEdits.LinkByRole(ids, [MaterialKind.Timber]).Apply(d);
        foreach (var id in ids)
        {
            var m = next.Members[id];
            var link = m.Criterion!;
            var merged = new Dictionary<string, string>(link.Options ?? new Dictionary<string, string>());
            foreach (var kv in options)
                merged[kv.Key] = kv.Value;
            next = next with { Members = next.Members.SetItem(id, m.With(criterion: (link with { Options = merged }, m.Design))) };
        }

        return next;
    }
}
