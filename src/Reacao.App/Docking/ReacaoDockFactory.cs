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
public sealed class ReacaoDockFactory(ProjectPaneViewModel project, PropertiesPaneViewModel properties, ViewDocumentViewModel view3d) : Factory
{
    public ProjectPaneViewModel Project { get; } = project;

    public PropertiesPaneViewModel Properties { get; } = properties;

    public ViewDocumentViewModel View3D { get; } = view3d;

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
        var views = new DocumentDock
        {
            Id = "Views",
            IsCollapsable = false,
            ActiveDockable = View3D,
            VisibleDockables = CreateList<IDockable>(View3D),
        };
        var main = new ProportionalDock
        {
            Id = "Main",
            Orientation = Orientation.Horizontal,
            VisibleDockables = CreateList<IDockable>(left, new ProportionalDockSplitter(), views, new ProportionalDockSplitter(), right),
        };

        var root = CreateRootDock();
        root.Id = "Root";
        root.VisibleDockables = CreateList<IDockable>(main);
        root.ActiveDockable = main;
        root.DefaultDockable = main;
        return root;
    }
}
