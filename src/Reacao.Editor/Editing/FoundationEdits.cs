using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Fundações do documento (formato 24, ADR 0248), editadas pela janela de Fundações (ADR 0131): cada uma com desfazer.</summary>
public static class FoundationEdits
{
    /// <summary>Próximo número livre de fundação.</summary>
    public static int NextId(ModelDocument d) => d.Foundations.Count == 0 ? 1 : d.Foundations.Max(f => f.Id) + 1;

    /// <summary>Grava a fundação: troca a de mesmo número ou acrescenta. Valores inválidos são recusados.</summary>
    public static EditCommand Set(Foundation f)
    {
        if (f.Validate() is { Count: > 0 } errors)
            throw new ArgumentException(string.Join(Environment.NewLine, errors));
        return new("edit.foundation", d => d.Foundations.FindIndex(x => x.Id == f.Id) is var i and >= 0
            ? Equals(d.Foundations[i], f) ? d : d with { Foundations = d.Foundations.SetItem(i, f) }
            : d with { Foundations = d.Foundations.Add(f) }, f.Id);
    }

    public static EditCommand Remove(IReadOnlyCollection<int> ids) =>
        new("edit.removeFoundations", d => d with { Foundations = d.Foundations.RemoveAll(f => ids.Contains(f.Id)) }, ids.Count);
}
