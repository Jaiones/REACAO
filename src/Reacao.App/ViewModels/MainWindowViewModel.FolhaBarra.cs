using Reacao.Codes.Memorial;
using Reacao.Editor.Reports;

namespace Reacao.App.ViewModels;

// Folha de esforços da barra (ou da laje) selecionada: diagramas, armadura adotada, verificação e ligações das pontas, num
// HTML que abre no navegador. Usa o memorial guardado (os mesmos números do memorial e da faixa de verificação).
public sealed partial class MainWindowViewModel
{
    public void OpenMemberSheet() => Track(OpenMemberSheetAsync());

    /// <summary>
    /// Grava a folha e a abre; devolve o caminho (nulo sem resultado ou sem barra selecionada). Sem barra na seleção e com
    /// uma laje selecionada, abre a folha da laje.
    /// </summary>
    public Task<string?> OpenMemberSheetAsync(int? memberId = null)
    {
        if (memberId is null && Interaction?.Selection is { Members.Count: 0, Plates.Count: 1 } s)
            return OpenSheetAsync(s.Plates.First(), "slab", (model, memorial) => MemberSheet.SlabHtml(model, memorial, s.Plates.First()));
        var id = memberId ?? Interaction?.Selection.Members.FirstOrDefault() ?? 0;
        return OpenSheetAsync(id, "member", (model, memorial) => MemberSheet.Html(model, CurrentResults(), memorial, id));
    }

    /// <summary>Folha da laje (duplo clique na laje no desenho).</summary>
    public Task<string?> OpenSlabSheetAsync(int plateId) =>
        OpenSheetAsync(plateId, "slab", (model, memorial) => MemberSheet.SlabHtml(model, memorial, plateId));

    private async Task<string?> OpenSheetAsync(int id, string kind, Func<Reacao.Core.Model.StructuralModel, ApostilaDocument, string?> build)
    {
        var set = CurrentResults();
        if (!set.HasResults)
        {
            Message = _l["memberSheet.needResults"];
            return null;
        }

        if (id == 0)
        {
            Message = _l["memberSheet.select"];
            return null;
        }

        var model = MemorialModel();
        string? html;
        try
        {
            html = await RunAsync(_l["progress.stage.memorial"], (progress, token) =>
                build(model, BuildMemorial(model, set, ApostilaLevel.Technical, null, progress, token)));
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        if (html is null)
        {
            Message = _l["memberSheet.select"];
            return null;
        }

        var path = Path.Combine(Path.GetTempPath(), $"reacao-{kind}-{id}.html");
        await File.WriteAllTextAsync(path, html, new System.Text.UTF8Encoding(true));
        Message = _l.Format("memberSheet.saved", _l.Format("memberSheet.kind." + kind, id), path);
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            // Sem navegador registrado: o caminho está na mensagem.
        }

        return path;
    }
}
