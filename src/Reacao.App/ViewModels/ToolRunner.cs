using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Localization;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Reacao.Editor.Session;

namespace Reacao.App.ViewModels;

/// <summary>Opção de lista com texto traduzido.</summary>
public sealed record Choice<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

/// <summary>
/// Opções das ferramentas, mostradas no painel Propriedades enquanto a ferramenta está ativa (estado só de tela).
/// A escolha de seção e material no catálogo completo entra com o inspetor (item 6); aqui a lista traz as seções e
/// materiais em uso e alguns perfis e aços comuns do catálogo.
/// </summary>
public sealed partial class ToolOptions : ObservableObject
{
    /// <summary>Perfis oferecidos quando o modelo ainda não tem barras (designações dos catálogos embutidos).</summary>
    public static readonly string[] CommonProfiles = ["W 150 x 13,0", "W 200 x 15,0", "W 200 x 22,5", "W 250 x 25,3", "W 310 x 32,7", "U 152 x 12,2", "L 50,80 x 4,76"];

    public ObservableCollection<Section> Sections { get; } = [];

    /// <summary>Perfis do usuário, oferecidos depois dos comuns.</summary>
    public Reacao.Editor.Catalog.UserProfileRegistry? UserProfiles { get; init; }

    public ObservableCollection<Material> Materials { get; } = [];

    public ObservableCollection<Choice<SupportType>> SupportTypes { get; } = [];

    public ObservableCollection<Choice<LoadDirection>> Directions { get; } = [];

    [ObservableProperty]
    private Section? _section;

    [ObservableProperty]
    private Material? _material;

    /// <summary>Barra encadeada: o fim de uma é o começo da próxima.</summary>
    [ObservableProperty]
    private bool _chain = true;

    [ObservableProperty]
    private Choice<SupportType>? _supportType;

    [ObservableProperty]
    private double _fx;

    [ObservableProperty]
    private double _fy;

    [ObservableProperty]
    private double _fz = -10;

    [ObservableProperty]
    private Choice<LoadDirection>? _direction;

    [ObservableProperty]
    private double _lineLoad = -5;

    [ObservableProperty]
    private int _arrayCount = 3;

    partial void OnArrayCountChanged(int value)
    {
        if (value < 1)
            ArrayCount = 1;
        else if (value > 200)
            ArrayCount = 200;
    }

    /// <summary>Esquece a seção e o material escolhidos (projeto novo ou aberto): voltam a ser os mais usados do modelo.</summary>
    public void Reset()
    {
        Section = null;
        Material = null;
    }

    /// <summary>Atualiza as listas pelo documento e pelo idioma, mantendo as escolhas quando possível.</summary>
    public void Refresh(ModelDocument document, Localizer l)
    {
        var keepSection = Section?.Name;
        Sections.Clear();
        foreach (var s in document.SectionsInUse.OrderBy(s => s.Name, StringComparer.Ordinal))
            Sections.Add(s);
        foreach (var name in CommonProfiles)
        {
            if (Sections.Any(s => s.Name == name))
                continue;
            if (ProfileCatalogs.FindAll(name).FirstOrDefault() is { } p)
                Sections.Add(p.ToCoreSection());
        }

        foreach (var p in UserProfiles?.Catalog?.Profiles ?? [])
        {
            if (Sections.All(s => s.Name != p.Designation))
                Sections.Add(p.ToCoreSection());
        }

        var used = MostUsed(document);
        Section = Sections.FirstOrDefault(s => s.Name == keepSection)
                  ?? Sections.FirstOrDefault(s => s.Name == used)
                  ?? Sections.FirstOrDefault();

        var keepMaterial = Material?.Name;
        Materials.Clear();
        foreach (var m in document.MaterialsInUse.OrderBy(m => m.Name, StringComparer.Ordinal))
            Materials.Add(m);
        foreach (var g in new[] { SteelGrades.A572Grade50, SteelGrades.A36 })
        {
            if (Materials.All(m => m.Name != g.Name))
                Materials.Add(g.ToCoreMaterial());
        }

        Material = Materials.FirstOrDefault(m => m.Name == keepMaterial) ?? Materials.First();

        var support = SupportType?.Value ?? Editor.Editing.SupportType.Pinned;
        SupportTypes.Clear();
        foreach (var t in Enum.GetValues<SupportType>())
            SupportTypes.Add(new(l["support." + t.ToString().ToLowerInvariant()], t));
        SupportType = SupportTypes.First(c => c.Value == support);

        var dir = Direction?.Value ?? LoadDirection.GlobalZ;
        Directions.Clear();
        foreach (var d in new[] { LoadDirection.GlobalZ, LoadDirection.GlobalX, LoadDirection.GlobalY, LoadDirection.LocalZ, LoadDirection.LocalY })
            Directions.Add(new(l["direction." + d], d));
        Direction = Directions.First(c => c.Value == dir);
    }

    private static string? MostUsed(ModelDocument d) =>
        d.Members.Values.GroupBy(m => m.Section.Name).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
}

/// <summary>
/// Executa as ferramentas de desenho e edição (roteiro v0.2, item 5) a partir dos pontos e cliques das vistas. Fica
/// fora da tela para ser testado: as vistas só entregam o ponto já atraído (<see cref="Point"/>) ou os elementos
/// clicados (<see cref="Pick"/>).
/// </summary>
public sealed partial class ToolRunner : ObservableObject
{
    private readonly DocumentSession _session;
    private readonly InteractionState _i;
    private readonly Localizer _l;
    private readonly Func<int?> _activeCase;
    private Vec3? _first;

    public ToolRunner(DocumentSession session, InteractionState interaction, ToolOptions options, Localizer l, Func<int?> activeCase)
    {
        _session = session;
        _i = interaction;
        Options = options;
        _l = l;
        _activeCase = activeCase;
        _i.PlacePoint = Point;
        _i.PickElements = Pick;
        _l.LanguageChanged += (_, _) => RefreshPrompt();
    }

    public ToolOptions Options { get; }

    /// <summary>Mensagem da última ação (vai para a barra de status).</summary>
    [ObservableProperty]
    private string _message = "";

    /// <summary>Etapa da ferramenta (0 = esperando o primeiro ponto).</summary>
    public int Step { get; private set; }

    /// <summary>Ferramentas que pedem pontos; as demais pedem elementos.</summary>
    public static bool IsPointTool(ToolMode t) => t is ToolMode.Node or ToolMode.Member or ToolMode.Move or ToolMode.Copy
        or ToolMode.Mirror or ToolMode.Array or ToolMode.Measure;

    /// <summary>Que elementos a ferramenta de clique aceita.</summary>
    public static ElementKinds PickKinds(ToolMode t) => t switch
    {
        ToolMode.Support or ToolMode.NodalLoad => ElementKinds.Nodes,
        ToolMode.MemberLoad => ElementKinds.Members,
        _ => ElementKinds.All,
    };

    /// <summary>Liga a ferramenta. Devolve falso (com a mensagem) se faltar seleção ou caso de carga.</summary>
    public bool Start(ToolMode tool)
    {
        Message = "";
        if (tool is ToolMode.Move or ToolMode.Copy or ToolMode.Mirror or ToolMode.Array && _i.Selection.IsEmpty)
        {
            Message = _l["tool.needSelection"];
            return false;
        }

        if (tool is ToolMode.NodalLoad or ToolMode.MemberLoad && _activeCase() is null)
        {
            Message = _l["tool.needCase"];
            return false;
        }

        Options.Refresh(_session.Document, _l);
        _first = null;
        Step = 0;
        _i.LastPoint = null;
        _i.Tool = tool;
        if (tool is ToolMode.Node or ToolMode.Member or ToolMode.Measure)
            _i.Selection = SelectionSet.Empty;
        RefreshPrompt();

        // Apoio e cargas com elementos já selecionados: aplica na hora e segue com a ferramenta para mais cliques.
        if (!IsPointTool(tool) && !_i.Selection.Filter(PickKinds(tool)).IsEmpty)
            Pick(_i.Selection);
        return true;
    }

    /// <summary>Esc: volta uma etapa; na primeira, sai da ferramenta.</summary>
    public void Escape()
    {
        if (Step > 0)
        {
            Step = 0;
            _first = null;
            _i.LastPoint = null;
            RefreshPrompt();
            return;
        }

        _i.Tool = ToolMode.Select;
        _i.Prompt = "";
    }

    /// <summary>Ponto dado na vista (já atraído) ou digitado.</summary>
    public bool Point(Vec3 p, WorkPlane plane)
    {
        switch (_i.Tool)
        {
            case ToolMode.Node:
                return PlaceNode(p);

            case ToolMode.Member:
                if (Step == 0)
                    return Begin(p);
                var count = _session.Document.Members.Count;
                if (Options.Section is null || Options.Material is null)
                    return false;
                _session.History.Execute(DrawEdits.AddMember(_first!.Value, p, Options.Section, Options.Material));
                var created = _session.Document.Members.Count > count;
                Message = created
                    ? _l.Format("tool.member.created", _session.Document.Members.Keys.Max(), Options.Section.Name)
                    : _l["tool.member.skipped"];
                if (Options.Chain)
                {
                    _first = p;
                    _i.LastPoint = p;
                }
                else
                {
                    Step = 0;
                    _first = null;
                    _i.LastPoint = null;
                }

                RefreshPrompt();
                return created;

            case ToolMode.Move or ToolMode.Copy or ToolMode.Array:
                if (Step == 0)
                    return Begin(p);
                var delta = p - _first!.Value;
                var before = _session.Document;
                var selection = _i.Selection;
                var edit = _i.Tool switch
                {
                    ToolMode.Move => DrawEdits.Move(selection, delta),
                    ToolMode.Copy => DrawEdits.Copy(selection, delta),
                    _ => DrawEdits.Array(selection, delta, Options.ArrayCount),
                };
                var changed = _session.History.Execute(edit);
                if (_i.Tool != ToolMode.Move && changed)
                    _i.Selection = Added(before, _session.Document);
                Message = _l.Format("tool.done." + _i.Tool.ToString().ToLowerInvariant(), selection.Count, Length(delta));
                Finish();
                return changed;

            case ToolMode.Mirror:
                if (Step == 0)
                    return Begin(p);
                var axis = p - _first!.Value;
                var normal = Vec3.Cross(axis, plane.Normal);
                if (axis.Length < 1e-9 || normal.Length < 1e-9)
                {
                    Message = _l["tool.mirror.badAxis"];
                    return false;
                }

                var doc0 = _session.Document;
                var sel = _i.Selection;
                var ok = _session.History.Execute(DrawEdits.Mirror(sel, _first.Value, normal));
                if (ok)
                    _i.Selection = Added(doc0, _session.Document);
                Message = _l.Format("tool.done.mirror", sel.Count);
                Finish();
                return ok;

            case ToolMode.Measure:
                if (Step == 0)
                    return Begin(p);
                var d = p - _first!.Value;
                var c = _l.Culture;
                Message = _l.Format("tool.measure.result", Length(d), d.X.ToString("0.000", c), d.Y.ToString("0.000", c), d.Z.ToString("0.000", c));
                Step = 0;
                _first = null;
                _i.LastPoint = null;
                RefreshPrompt();
                return true;

            default:
                return false;
        }
    }

    /// <summary>Elementos clicados ou apanhados no retângulo, com uma ferramenta de clique (apoio e cargas).</summary>
    public void Pick(SelectionSet picked)
    {
        var tool = _i.Tool;
        picked = picked.Filter(PickKinds(tool));
        if (picked.IsEmpty)
            return;
        switch (tool)
        {
            case ToolMode.Support when Options.SupportType is { } t:
                _session.History.Execute(DrawEdits.SetSupports(picked.Nodes, t.Value));
                Message = _l.Format("tool.support.done", t.Label, picked.Nodes.Count);
                break;
            case ToolMode.NodalLoad when _activeCase() is { } key:
                _session.History.Execute(DrawEdits.AddNodalLoads(key, picked.Nodes, Options.Fx, Options.Fy, Options.Fz));
                Message = _l.Format("tool.load.done", picked.Nodes.Count);
                break;
            case ToolMode.MemberLoad when _activeCase() is { } key && Options.Direction is { } dir:
                _session.History.Execute(DrawEdits.AddMemberLoads(key, picked.Members, dir.Value, Options.LineLoad));
                Message = _l.Format("tool.load.done", picked.Members.Count);
                break;
        }
    }

    /// <summary>Ferramenta Nó: cria o nó no ponto (com desfazer). Se já há um nó ali, só passa a usá-lo como base.</summary>
    public bool PlaceNode(Vec3 p)
    {
        _i.LastPoint = p;
        if (DrawEdits.NodeAt(_session.Document, p) is { } existing)
        {
            Message = _l.Format("tool.node.exists", existing.Id);
            return false;
        }

        var (x, y, z) = (DrawEdits.Round(p.X), DrawEdits.Round(p.Y), DrawEdits.Round(p.Z));
        _session.History.Execute(ModelEdits.AddNode(x, y, z));
        Message = _l.Format("tool.node.created", _session.Document.Nodes.Keys.Max(), FormatPoint(new Vec3(x, y, z)));
        return true;
    }

    private bool Begin(Vec3 p)
    {
        _first = p;
        _i.LastPoint = p;
        Step = 1;
        RefreshPrompt();
        return true;
    }

    private void Finish()
    {
        Step = 0;
        _first = null;
        _i.LastPoint = null;
        _i.Tool = ToolMode.Select;
        _i.Prompt = "";
    }

    private string Length(Vec3 v) => v.Length.ToString("0.000", _l.Culture);

    private string FormatPoint(Vec3 p) =>
        string.Format(_l.Culture, "X {0:0.00}   Y {1:0.00}   Z {2:0.00} m", p.X + 0.0, p.Y + 0.0, p.Z + 0.0);

    /// <summary>Elementos que apareceram entre dois documentos (os criados por uma cópia).</summary>
    private static SelectionSet Added(ModelDocument before, ModelDocument after) => SelectionSet.Of(
        after.Nodes.Keys.Where(k => !before.Nodes.ContainsKey(k)),
        after.Members.Keys.Where(k => !before.Members.ContainsKey(k)));

    public void RefreshPrompt()
    {
        var t = _i.Tool;
        _i.Prompt = t == ToolMode.Select ? "" : _l[$"tool.{t.ToString().ToLowerInvariant()}.prompt{(IsPointTool(t) && t != ToolMode.Node ? Step.ToString(System.Globalization.CultureInfo.InvariantCulture) : "")}"];
    }
}
