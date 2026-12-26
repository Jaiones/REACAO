using Reacao.Codes.Memorial;
using Reacao.Editor.Reports;

namespace Reacao.App.ViewModels;

// Folha de esforços da barra selecionada: diagramas, combinação, verificação e ligações das pontas, num HTML que abre no
// navegador. Usa o memorial guardado (os mesmos números do memorial e da faixa de verificação).
public sealed partial class MainWindowViewModel
{
    public void OpenMemberSheet() => Track(OpenMemberSheetAsync());

    /// <summary>Grava a folha e a abre; devolve o caminho (nulo sem resultado ou sem barra selecionada).</summary>
    public async Task<string?> OpenMemberSheetAsync(int? memberId = null)
    {
        var set = CurrentResults();
        if (!set.HasResults)
        {
            Message = _l["memberSheet.needResults"];
            return null;
        }

        if ((memberId ?? Interaction?.Selection.Members.FirstOrDefault()) is not int id || id == 0)
        {
            Message = _l["memberSheet.select"];
            return null;
        }

        var model = MemorialModel();
        string? html;
        try
        {
            html = await RunAsync(_l["progress.stage.memorial"], (progress, token) =>
                MemberSheet.Html(model, set, BuildMemorial(model, set, ApostilaLevel.Technical, null, progress, token), id));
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

        var path = Path.Combine(Path.GetTempPath(), $"reacao-barra-{id}.html");
        await File.WriteAllTextAsync(path, html, new System.Text.UTF8Encoding(true));
        Message = _l.Format("memberSheet.saved", id, path);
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
