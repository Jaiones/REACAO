using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Memorial e apostila (10.2b). Arquivo próprio para a frente não mexer nos outros trechos.
public sealed partial class MainWindowViewModel
{
    public MemorialViewModel? Memorial { get; private set; }

    /// <summary>Abre a tela do memorial: nível do documento e o botão que grava o HTML e o abre no navegador.</summary>
    public void OpenMemorial()
    {
        if (Memorial?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(Memorial))
        {
            Memorial = new MemorialViewModel(_l)
            {
                Source = () => (CurrentResults(), MemorialModel()),
                Builder = BuildMemorial,
                Work = this,
                PickPath = name => Files.PickExchangeSaveAsync((Session.FileName is { } f ? Path.GetFileNameWithoutExtension(f) + "-" : "") + name, "html"),
                PickPdfPath = name => Files.PickExchangeSaveAsync((Session.FileName is { } f ? Path.GetFileNameWithoutExtension(f) + "-" : "") + name, "pdf"),
                AskFillCover = message => Dialogs.AskYesNoAsync(_l["memorial.cover.title"], message, _l["memorial.cover.fill"], _l["memorial.cover.anyway"]),
                OpenProjectData = () => OpenCriteria(CriteriaSection.General),
                OpenFile = path =>
                {
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
                    }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
                    {
                        // Sem navegador registrado: o arquivo fica gravado e o caminho já está na mensagem.
                    }
                },
            };
            WhenClosed(Memorial, Memorial.Abandon);
        }

        Dock.AddDocument(Memorial);
    }
}
