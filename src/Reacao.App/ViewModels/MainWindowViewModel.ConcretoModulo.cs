using Reacao.App.Modules.Concreto;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels;

// Módulo Concreto em janela própria (molde da ADR 0100): detalhamento do elemento, com as configurações do concreto em outra janela.
public sealed partial class MainWindowViewModel
{
    /// <summary>Estado da janela do módulo Concreto; criado na primeira abertura e reaproveitado.</summary>
    public ConcreteModuleViewModel? ConcreteModule { get; private set; }

    /// <summary>A janela principal mostra (ou traz para a frente) a janela do módulo.</summary>
    public event Action<ConcreteModuleViewModel>? ConcreteModuleRequested;

    /// <summary>A janela principal mostra (ou traz para a frente) a janela das configurações do concreto.</summary>
    public event Action<ConcreteModuleViewModel>? ConcreteSettingsRequested;

    /// <summary>
    /// Roda o detalhe da peça fora da tela (a janela principal liga). Vai ao módulo já na criação: a primeira abertura escolhe
    /// uma peça antes de a janela do módulo existir e, sem isto, travava a tela no detalhe dela.
    /// </summary>
    public Action<Action, Action>? RunInBackground { get; set; }

    public void OpenConcreteSettings()
    {
        var vm = RefreshedConcrete();
        ConcreteSettingsRequested?.Invoke(vm);
    }

    public void OpenConcreteModule()
    {
        var selected = Interaction?.Selection.Members.FirstOrDefault() ?? 0;
        OpenConcrete(vm => vm.Show(selected));
    }

    public void OpenConcreteElement(int memberId) => OpenConcrete(vm => vm.Show(memberId));

    private void OpenConcrete(Action<ConcreteModuleViewModel> show)
    {
        var vm = RefreshedConcrete();
        show(vm);
        ConcreteModuleRequested?.Invoke(vm);
    }

    private ConcreteModuleViewModel RefreshedConcrete()
    {
        if (ConcreteModule is null)
        {
            ConcreteModule = new ConcreteModuleViewModel(_l, () => CurrentResults(d => d with { DesignCriteria = [] }), edit => Session.History.Execute(edit))
            {
                PickQuantitiesPath = () => Files.PickCsvSaveAsync((Session.FileName is { } f ? Path.GetFileNameWithoutExtension(f) : ExampleName ?? _l["title.untitled"]) + "-quantitativo-concreto"),
                OpenSettings = OpenConcreteSettings,
                OpenFoundations = OpenFoundations,
                RunInBackground = RunInBackground,
            };
            Session.Changed += (_, _) => ConcreteModule.Refresh(Session.Document);
        }

        ConcreteModule.Refresh(Session.Document);
        ConcreteModule.SuggestStairBeams(Interaction?.Selection.Members ?? Enumerable.Empty<int>());
        return ConcreteModule;
    }
}
