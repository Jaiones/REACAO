using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Quantitativo do modelo (5.3b): acompanha o documento enquanto está aberto.
public sealed partial class MainWindowViewModel
{
    public QuantitiesViewModel? QuantitiesPane { get; private set; }

    public void OpenQuantities()
    {
        if (QuantitiesPane is null)
        {
            QuantitiesPane = new QuantitiesViewModel(_l)
            {
                PickPath = () => Files.PickCsvSaveAsync((Session.FileName is { } f ? Path.GetFileNameWithoutExtension(f) : ExampleName ?? _l["title.untitled"]) + "-quantitativo"),
            };
            Session.Changed += (_, _) => QuantitiesPane.Refresh(Reacao.Editor.Document.ModelBridge.ToModel(Session.Document));
        }

        QuantitiesPane.Refresh(Reacao.Editor.Document.ModelBridge.ToModel(Session.Document));
        Dock.AddDocument(QuantitiesPane);
    }
}
