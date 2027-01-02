using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Sapatas corridas sob parede do documento (formato 69, ADR 0293), cada edição com desfazer.</summary>
public static class StripFootingEdits
{
    /// <summary>Próximo número livre.</summary>
    public static int NextId(ModelDocument d) => d.StripFootings.Count == 0 ? 1 : d.StripFootings.Max(f => f.Id) + 1;

    /// <summary>Grava a sapata corrida: troca a de mesmo número ou acrescenta. Valores inválidos e parede que não existe são recusados.</summary>
    public static EditCommand Set(StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Validate() is { Count: > 0 } errors)
            throw new ArgumentException(string.Join(Environment.NewLine, errors));
        return new("edit.stripFooting", d =>
        {
            if (f.Wall is { } wall && !(d.Plates.TryGetValue(wall, out var plate) && Results.SlabChecks.IsConcreteWall(plate)))
                throw new ArgumentException($"A parede de concreto {wall} não existe no modelo.");
            if (f.Wall is { } taken && d.StripFootings.FirstOrDefault(x => x.Wall == taken && x.Id != f.Id) is { } other)
                throw new ArgumentException($"A parede {taken} já está na sapata corrida {other.Id}.");
            if (f.Tie?.InnerStrip is { } inner && d.StripFootings.All(x => x.Id != inner))
                throw new ArgumentException($"A sapata corrida {inner}, que seguraria as travessas, não existe.");
            if (f.Tie?.InnerNodes?.Where(n => !d.Foundations.Any(g => g.Columns.Any(c => c.Node == n))).ToList() is { Count: > 0 } bare)
                throw new ArgumentException($"Para segurar as travessas, os nós {string.Join(", ", bare)} precisam ter fundação gravada.");
            return d with { StripFootings = [.. d.StripFootings.RemoveAll(x => x.Id == f.Id).Append(f).OrderBy(x => x.Id)] };
        }, f.Id);
    }

    public static EditCommand Remove(IReadOnlyCollection<int> ids) =>
        new("edit.removeStripFootings", d => d with { StripFootings = d.StripFootings.RemoveAll(f => ids.Contains(f.Id)) }, ids.Count);
}
