using System.Globalization;
using Reacao.OpenSees;
using Reacao.Editor.Results;
using Reacao.Editor.Catalog;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Reacao.App.Commands;
using Reacao.App.Docking;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.Themes;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;

namespace Reacao.App.ViewModels;

// Painéis e janelas abertos pela faixa. Parte da MainWindowViewModel.cs: cada área num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public sealed partial class MainWindowViewModel
{
    /// <summary>Motor da análise e painel do OpenSees (criado na primeira vez que é pedido).</summary>
    public EnginesViewModel Engines => _engines ??= new EnginesViewModel(_l, () => OpenSees, Session.Document.Analysis.Engine,
        _settings.OpenSeesPython,
        mode => Session.History.Execute(CriteriaEdits.SetEngine(mode)),
        python => Update(_settings with { OpenSeesPython = string.IsNullOrWhiteSpace(python) ? null : python }));

    private EnginesViewModel? _engines;

    /// <summary>Ponte com o OpenSees (a de verdade; os testes trocam por um dublê antes de usar).</summary>
    public IOpenSeesService OpenSees { get; set; } = OpenSeesService.Instance;

    public void OpenEngines() => Dock.AddDocument(Engines);

    /// <summary>Gerador de eixos e níveis (criado na primeira vez que é pedido).</summary>
    public ReferencesViewModel? AxesPane { get; private set; }

    public ReferencesViewModel? LevelsPane { get; private set; }

    public void OpenAxes()
    {
        AxesPane ??= new ReferencesViewModel(_l, edit => Session.History.Execute(edit), levels: false);
        AxesPane.Refresh(Session.Document);
        Dock.AddDocument(AxesPane);
    }

    public void OpenLevels()
    {
        LevelsPane ??= new ReferencesViewModel(_l, edit => Session.History.Execute(edit), levels: true)
        {
            Library = UnderlayLibrary,
            PickIfc = () => Files.PickExchangeOpenAsync("ifc"),
        };
        LevelsPane.Refresh(Session.Document);
        Dock.AddDocument(LevelsPane);
    }

    /// <summary>Janela Tipo de barra (projeto da barra e disposição, formato 7), para as barras selecionadas.</summary>
    public MemberDesignViewModel? MemberDesign { get; private set; }

    public void OpenMemberDesign()
    {
        MemberDesign ??= new MemberDesignViewModel(_l, edit => Session.History.Execute(edit));
        MemberDesign.Refresh(Session.Document, Interaction.Selection);
        Dock.AddDocument(MemberDesign);
    }

    public void OpenMemberDesignAt(int tab)
    {
        OpenMemberDesign();
        MemberDesign!.SelectedTab = tab;
    }

    /// <summary>Janela Liberações das barras selecionadas.</summary>
    public ReleasesViewModel? Releases { get; private set; }

    /// <summary>Botão Seção: a janela do catálogo para as barras selecionadas, com a seção comum (ou a primeira) marcada.</summary>
    public async void AssignSection() => await AssignSectionAsync();

    public async Task AssignSectionAsync()
    {
        var ids = Interaction.Selection.Members.Where(Session.Document.Members.ContainsKey).ToList();
        if (ids.Count == 0)
            return;
        var current = Session.Document.Members[ids[0]].Section;
        if (await Dialogs.PickSectionAsync(current.Name, current.Profile) is { } chosen)
            Session.History.Execute(Reacao.Editor.Editing.PropertyEdits.SetMembers(ids,
                new Reacao.Editor.Editing.MemberChanges { Section = chosen }));
    }

    /// <summary>Reaproveitar pavimento: copiar o andar para outros e propagar mudanças para os iguais.</summary>
    public StoriesViewModel? Stories { get; private set; }

    public void OpenStories()
    {
        Stories ??= new StoriesViewModel(_l, edit => Session.History.Execute(edit));
        Stories.Refresh(Session.Document);
        Dock.AddDocument(Stories);
    }

    public void OpenReleases()
    {
        Releases ??= new ReleasesViewModel(_l, edit => Session.History.Execute(edit));
        Releases.Refresh(Session.Document, Interaction.Selection);
        Dock.AddDocument(Releases);
    }

    /// <summary>Gerenciador de camadas (criado na primeira vez que é pedido).</summary>
    public LayersViewModel? Layers { get; private set; }

    /// <summary>Máscaras DWG (criado na primeira vez; continua vivo se a aba fechar, para a máscara não sumir).</summary>
    public UnderlaysViewModel? Underlays { get; private set; }

    /// <summary>Desenhos das máscaras do documento (lidos uma vez).</summary>
    private UnderlayLibrary? _underlayLibrary;

    private UnderlayLibrary UnderlayLibrary => _underlayLibrary ??= new UnderlayLibrary
    {
        ProjectFolder = () => Session?.FilePath is { } f ? System.IO.Path.GetDirectoryName(f) : null,
    };

    public GeneratorsViewModel? Generators { get; private set; }

    /// <summary>Geradores paramétricos: o pórtico plano gera como um passo do desfazer (issue #121).</summary>
    public void OpenGenerators()
    {
        if (Generators is null)
        {
            // Gerou: a vista 3D vem para a frente, enquadrada, para quem começa ver o modelo (caminho do zero, 26/12).
            Generators = new GeneratorsViewModel(_l, Tools.Options.Sections, Tools.Options.Materials, edit => ShowGenerated(Session.History.Execute(edit)),
                Dock.Properties.PickSection);
            Tools.Options.Refreshed += Generators.Refresh;
            Generators.CurrentDocument = () => Session.Document;
            Generators.Confirm = text => Dialogs.AskYesNoAsync(_l["gen.shed.replace.title"], text, _l["gen.shed.replace.yes"], _l["gen.shed.replace.no"]);
            Generators.PropertyChanged += (_, e) =>
            {
                if (_generatedNote && e.PropertyName == nameof(GeneratorsViewModel.Message) && Generators.Message.Length > 0)
                    (Message, _generatedNote) = (Generators.Message, false);
            };
        }

        Generators.Refresh();
        Dock.AddDocument(Generators);
    }

    public BehaviorHelpViewModel? BehaviorHelp { get; private set; }

    /// <summary>Explicação de como a barra trabalha, com o botão que aplica às barras selecionadas.</summary>
    public void OpenBehaviorHelp()
    {
        BehaviorHelp ??= new BehaviorHelpViewModel(_l, () => Interaction.Selection.Members, edit => Session.History.Execute(edit));
        BehaviorHelp.Refresh();
        Dock.AddDocument(BehaviorHelp);
    }

    public void OpenUnderlays()
    {
        Underlays ??= new UnderlaysViewModel(_l, () => Files.PickDrawingAsync(), StartTool, edit => Session.History.Execute(edit),
            () => ActiveView is { Kind: ViewKind.Plan, SelectedPlane.Value: { } z } ? z : Session.Document.Levels.Select(l => l.Elevation).DefaultIfEmpty(0).Min(),
            UnderlayLibrary)
        {
            Document = () => Session.Document,
            ReviewSections = ReviewSections,
            SelectEntities = SelectEntities,
            Propose = (client, ops, why, tags) =>
            {
                try
                {
                    // Propor de novo (com outras paredes na estrutura, por exemplo) troca o cartão anterior, em vez de somar outro.
                    if (Proposals is { } board)
                        board.Withdraw(client);
                    else
                        foreach (var old in Assistant.Pending.Where(x => x.Client == client).ToList())
                            Assistant.Reject(old.Id);
                    Assistant.Submit(client, why, ops, tags);
                    return null;
                }
                catch (Reacao.Editor.Assistant.ProposalException e)
                {
                    return e.Message;
                }
            },
            Redraw = () =>
            {
                Underlays?.Refresh(Session.Document);
                Display.Underlay = Session.Document.Underlays.Count == 0 ? Reacao.Editor.Scene.UnderlayGeometry.Empty : UnderlayLibrary.Geometry(Session.Document);
            },
        };
        Underlays.Refresh(Session.Document);
        Dock.AddBeside(Underlays);
    }

    public void OpenLayers()
    {
        Layers ??= new LayersViewModel(_l, edit => Session.History.Execute(edit), () => Interaction.Selection, s => Interaction.Selection = s);
        Layers.Refresh(Session.Document);
        Dock.AddDocument(Layers);
    }

    /// <summary>Gerenciador de casos de carga (criado na primeira vez que é pedido).</summary>
    public LoadCasesViewModel? LoadCases { get; private set; }

    public void OpenLoadCases()
    {
        LoadCases ??= new LoadCasesViewModel(_l, edit => Session.History.Execute(edit))
        {
            Activate = key =>
            {
                Dock.Project.SelectedCase = Dock.Project.Cases.FirstOrDefault(c => c.Value == key) ?? Dock.Project.SelectedCase;
                LoadCases?.Refresh(Session.Document, key);
            },
        };
        LoadCases.Refresh(Session.Document, ActiveCaseKey);
        Dock.AddDocument(LoadCases);
    }

    /// <summary>Tabelas do modelo (criadas na primeira vez que são pedidas).</summary>
    public TablesViewModel? Tables { get; private set; }

    /// <summary>Abre as tabelas na aba pedida.</summary>
    public void OpenTables(TableTab tab)
    {
        if (Tables is null)
        {
            Tables = new TablesViewModel(_l, edit => Session.History.Execute(edit))
            {
                SelectRows = (nodes, members) => Interaction.Selection = SelectionSet.Of(nodes, members),
                VisibleInView = () => (ActiveView ?? _views.FirstOrDefault())?.Shown(),
            };
            Tables.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TablesViewModel.Message) && Tables.Message.Length > 0)
                    Message = Tables.Message;
            };
        }

        Tables.Refresh(Session.Document, ActiveCaseKey);
        Tables.Show(tab);
        Dock.AddDocument(Tables);
    }

    private bool _generatedNote;

    private bool ShowGenerated(bool done)
    {
        if (done && Dock.View3D is { } view)
        {
            Dock.ActivateView(view);
            view.FitAll();
            _generatedNote = true; // a mensagem do gerador (com a sobrecarga lançada) vem logo depois, e vai para a barra
        }

        return done;
    }
}
