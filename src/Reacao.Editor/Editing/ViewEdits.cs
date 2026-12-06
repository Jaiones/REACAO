using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Vistas com nome guardadas no arquivo (formato 9, ADR 0039): salvar (acrescentar ou trocar pelo nome), renomear e
/// apagar, cada uma com desfazer, no padrão das camadas. Os números da vista são conferidos aqui com as mesmas regras
/// do núcleo, para o erro aparecer na hora e não ao gravar.
/// </summary>
public static class ViewEdits
{
    /// <summary>Vista pelo nome, sem diferenciar maiúsculas.</summary>
    public static ModelView? Find(ModelDocument d, string? name) =>
        name is null ? null : d.Views.FirstOrDefault(v => string.Equals(v.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Por que o nome não serve (vazio ou repetido), ou nulo se serve. <paramref name="except"/> é o nome atual, ao renomear.</summary>
    public static string? NameProblem(ModelDocument d, string? name, string? except = null)
    {
        var n = name?.Trim() ?? "";
        if (n.Length == 0)
            return "views.error.empty";
        if (Find(d, n) is { } other && !string.Equals(other.Name, except, StringComparison.OrdinalIgnoreCase))
            return "views.error.duplicate";
        return null;
    }

    /// <summary>Primeiro nome livre com o prefixo dado ("Corte 1", "Corte 2"...).</summary>
    public static string NextName(ModelDocument d, string prefix)
    {
        for (var i = 1; ; i++)
        {
            var name = $"{prefix} {i}";
            if (Find(d, name) is null)
                return name;
        }
    }

    /// <summary>Guarda a vista; se já existe uma com o mesmo nome, troca (salvar de novo atualiza a câmera, o plano...).</summary>
    public static EditCommand Save(ModelView view) =>
        new("edit.saveView", d =>
        {
            var named = view with { Name = view.Name?.Trim() ?? "" };
            if (named.Name.Length == 0)
                throw new InvalidOperationException("views.error.empty");
            Check(named);
            return Find(d, named.Name) is { } old
                ? d with { Views = d.Views.Replace(old, named with { Name = old.Name }) }
                : d with { Views = d.Views.Add(named) };
        }, view.Name);

    /// <summary>Troca o nome da vista.</summary>
    public static EditCommand Rename(string name, string newName) =>
        new("edit.renameView", d =>
        {
            if (Find(d, name) is not { } view || view.Name == newName.Trim())
                return d;
            if (NameProblem(d, newName, view.Name) is { } p)
                throw new InvalidOperationException(p);
            return d with { Views = d.Views.Replace(view, view with { Name = newName.Trim() }) };
        }, name, newName);

    /// <summary>Apaga a vista (o modelo não muda).</summary>
    public static EditCommand Delete(string name) =>
        new("edit.deleteView", d => Find(d, name) is { } view ? d with { Views = d.Views.Remove(view) } : d, name);

    // As mesmas regras do StructuralModel.AddView, para a edição falhar antes de chegar ao arquivo.
    private static void Check(ModelView v)
    {
        var probe = new StructuralModel();
        try
        {
            probe.AddView(v);
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("views.error.invalid");
        }
    }
}
