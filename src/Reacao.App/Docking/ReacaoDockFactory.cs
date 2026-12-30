using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Docking;

/// <summary>
/// Layout padrão dos painéis: Projeto à esquerda, vistas no centro, Propriedades à direita (identidade visual, ADR 0020).
/// É a camada fina entre o App e a biblioteca Dock (ADR 0020, decisão 4).
/// </summary>
public sealed class ReacaoDockFactory(ProjectPaneViewModel project, PropertiesPaneViewModel properties, ViewDocumentViewModel view3d,
    MessagesPaneViewModel? messages = null) : Factory
{
    /// <summary>Painel de mensagens, embaixo das vistas.</summary>
    public MessagesPaneViewModel? Messages { get; } = messages;

    public ProjectPaneViewModel Project { get; } = project;

    public PropertiesPaneViewModel Properties { get; } = properties;

    public ViewDocumentViewModel View3D { get; } = view3d;

    /// <summary>Área central das vistas (as divisões lado a lado criam outras ao lado desta).</summary>
    public DocumentDock? Views { get; private set; }

    /// <summary>Faixa de baixo (mensagens); as verificações por barra abrem aqui, por cima das mensagens.</summary>
    public ToolDock? Bottom { get; private set; }

    public override IRootDock CreateLayout()
    {
        var left = new ToolDock
        {
            Id = "LeftDock",
            Proportion = 0.16,
            Alignment = Alignment.Left,
            ActiveDockable = Project,
            VisibleDockables = CreateList<IDockable>(Project),
        };
        var right = new ToolDock
        {
            Id = "RightDock",
            Proportion = 0.18,
            Alignment = Alignment.Right,
            ActiveDockable = Properties,
            VisibleDockables = CreateList<IDockable>(Properties),
        };
        Views = new DocumentDock
        {
            Id = "Views",
            IsCollapsable = false,
            ActiveDockable = View3D,
            VisibleDockables = CreateList<IDockable>(View3D),
        };
        IDockable center = Views;
        if (Messages is not null)
        {
            var bottom = Bottom = new ToolDock
            {
                Id = "BottomDock",
                Proportion = 0.18,
                Alignment = Alignment.Bottom,
                ActiveDockable = Messages,
                VisibleDockables = CreateList<IDockable>(Messages),
            };
            Views.Proportion = 0.82;
            center = new ProportionalDock
            {
                Id = "Center",
                Orientation = Orientation.Vertical,
                VisibleDockables = CreateList<IDockable>(Views, new ProportionalDockSplitter(), bottom),
            };
        }

        var main = new ProportionalDock
        {
            Id = "Main",
            Orientation = Orientation.Horizontal,
            VisibleDockables = CreateList<IDockable>(left, new ProportionalDockSplitter(), center, new ProportionalDockSplitter(), right),
        };

        var root = CreateRootDock();
        root.Id = "Root";
        root.VisibleDockables = CreateList<IDockable>(main);
        root.ActiveDockable = main;
        root.DefaultDockable = main;
        return root;
    }

    /// <summary>Acrescenta a vista ao grupo de abas de <paramref name="beside"/> (ou ao central) e a ativa.</summary>
    public void AddView(ViewDocumentViewModel view, ViewDocumentViewModel? beside = null)
    {
        var dock = beside?.Owner as IDock ?? Views!;
        AddDockable(dock, view);
        SetActiveDockable(view);
        SetFocusedDockable(dock, view);
    }

    /// <summary>Traz uma vista já aberta para a frente; se foi fechada, devolve ao grupo central.</summary>
    public void ActivateView(ViewDocumentViewModel view) => AddDocument(view);

    /// <summary>Acrescenta um documento qualquer (tabelas) ao grupo central e o ativa.</summary>
    public void AddDocument(IDockable document)
    {
        var dock = Views!;
        if (document.Owner is null)
            AddDockable(dock, document);
        SetActiveDockable(document);
        if (document.Owner is IDock owner)
            SetFocusedDockable(owner, document);
    }

    /// <summary>
    /// Abre <paramref name="pane"/> na faixa de baixo, na frente das mensagens, e alarga a faixa para caber a conta; o 3D
    /// fica em cima com as cores. Sem faixa de baixo (testes sem mensagens), vai para o grupo central.
    /// </summary>
    public void AddBottom(IDockable pane)
    {
        if (Bottom is null || Views is null)
        {
            AddDocument(pane);
            return;
        }

        if (pane.Owner is null)
            AddDockable(Bottom, pane);
        SetActiveDockable(pane);
        SetFocusedDockable(Bottom, pane);
        if (Bottom.Proportion < 0.45)
        {
            Bottom.Proportion = 0.45;
            Views.Proportion = 0.55;
        }
    }

    private DocumentDock? _side;

    /// <summary>
    /// Abre <paramref name="pane"/> num grupo à direita das vistas, para o 3D continuar à mostra (percurso de novato, 26/12:
    /// Máscaras e Propostas abriam como aba por cima do 3D e escondiam a estrutura proposta). O grupo é um só e é reaproveitado.
    /// </summary>
    public void AddBeside(IDockable pane)
    {
        // Aberto antes como aba das vistas ("O que falta" pelo menu): sai de cima do 3D e vai para o grupo ao lado.
        if (pane.Owner == Views && pane is not ViewDocumentViewModel)
        {
            RemoveDockable(pane, collapse: false);
            pane.Owner = null;
        }

        if (pane.Owner is IDock owner && owner.VisibleDockables?.Contains(pane) == true)
        {
            SetActiveDockable(pane);
            SetFocusedDockable(owner, pane);
            return;
        }

        if (_side is not null)
        {
            AddDockable(_side, pane);
            SetActiveDockable(pane);
            SetFocusedDockable(_side, pane);
            return;
        }

        _side = SplitBeside(pane, Views!, sideShare: 0.4);
        if (_side is null)
            AddDocument(pane);
    }

    /// <summary>
    /// Fechar (ou soltar) a última aba desmonta o grupo ao lado. Ele é esquecido, senão o painel seguinte ia para um grupo fora
    /// da tela, e as vistas recebem de volta o espaço dele, senão a faixa de mensagens crescia a cada vez.
    /// </summary>
    public override void OnDockableRemoved(IDockable? dockable)
    {
        if (dockable is not null && dockable == _side)
        {
            if (_side.Owner == Views!.Owner)
                Views.Proportion += _side.Proportion;
            _side = null;
        }

        base.OnDockableRemoved(dockable);
    }

    /// <summary>Põe <paramref name="view"/> num grupo novo à direita do grupo de <paramref name="beside"/>.</summary>
    public void SplitRight(ViewDocumentViewModel view, ViewDocumentViewModel beside)
    {
        if (SplitBeside(view, beside.Owner as IDock ?? Views!) is null)
            AddView(view, beside);
    }

    private DocumentDock? SplitBeside(IDockable view, IDock dock, double sideShare = 0.5)
    {
        if (dock.Owner is not IDock parent || parent.VisibleDockables is null)
            return null;

        // Grupo de abas novo, com a mesma aparência do central, logo à direita do atual.
        var group = new DocumentDock
        {
            Id = "Views." + Guid.NewGuid().ToString("N")[..8],
            IsCollapsable = true,
            VisibleDockables = CreateList<IDockable>(view),
            ActiveDockable = view,
        };
        // Divide a largura do grupo atual ao meio.
        // O grupo novo leva sideShare da parte do atual (painéis ao lado ficam menores que o 3D).
        var whole = double.IsNaN(dock.Proportion) || dock.Proportion <= 0 ? 0.66 : dock.Proportion;
        dock.Proportion = whole * (1 - sideShare);
        group.Proportion = whole * sideShare;
        var index = parent.VisibleDockables.IndexOf(dock);
        InsertDockable(parent, new ProportionalDockSplitter(), index + 1);
        InsertDockable(parent, group, index + 2);
        InitDockable(group, parent);
        SetActiveDockable(view);
        SetFocusedDockable(group, view);
        return group;
    }
}
