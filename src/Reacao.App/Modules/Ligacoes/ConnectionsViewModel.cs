using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.App.ViewModels;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>Ligação na lista da janela.</summary>
public sealed record ConnectionRow(int Id, string Label);

/// <summary>Um campo editável da ligação escolhida: chave interna, rótulo com unidade e o texto digitado.</summary>
public sealed partial class ConnectionField(string key, string label, string text) : ObservableObject
{
    public string Key { get; } = key;

    public string Label { get; } = label;

    /// <summary>Campo de marcar (rosca no plano de corte) em vez de texto.</summary>
    public bool IsFlag => ConnectionForm.IsFlag(Key);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Checked))]
    private string _text = text;

    public bool Checked
    {
        get => Text != ConnectionForm.No;
        set => Text = value ? ConnectionForm.Yes : ConnectionForm.No;
    }
}

/// <summary>
/// Módulo auxiliar de Ligações (8.4, ADR 0100 e 0160), primeira parte: lista das ligações de aço do modelo, criar a
/// partir de duas barras selecionadas num nó, editar chapa, cantoneiras, parafusos e solda, excluir e verificar com a
/// cortante digitada (<see cref="ConnectionChecks.Check"/>). Cada mudança é um passo do desfazer da janela principal.
/// </summary>
public sealed partial class ConnectionsViewModel : ObservableObject
{
    private readonly Localizer _l;
    private readonly Action<EditCommand> _run;
    private ModelDocument _document = new();
    private SelectionSet _selection = SelectionSet.Empty;

    public ConnectionsViewModel(Localizer l, Action<EditCommand> run)
    {
        _l = l;
        _run = run;
        Kinds = new[] { "shearPlate", "doubleAngle", "endPlate" }.Select(k => new Choice<string>(l["connections.kind." + k], k)).ToList();
        Faces = Enum.GetValues<SupportFace>().Select(f => new Choice<SupportFace>(l["connections.face." + f], f)).ToList();
        NewKind = Kinds[0];
    }

    public IReadOnlyList<Choice<string>> Kinds { get; }

    public IReadOnlyList<Choice<SupportFace>> Faces { get; }

    public ObservableCollection<ConnectionRow> Rows { get; } = [];

    public ObservableCollection<ConnectionField> Fields { get; } = [];

    [ObservableProperty]
    private Choice<string>? _newKind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    private ConnectionRow? _selected;

    [ObservableProperty]
    private Choice<string>? _kind;

    [ObservableProperty]
    private Choice<SupportFace>? _face;

    [ObservableProperty]
    private string _members = "";

    [ObservableProperty]
    private string _shear = "";

    [ObservableProperty]
    private string _checkResult = "";

    [ObservableProperty]
    private string _error = "";

    [ObservableProperty]
    private string _selectionHint = "";

    /// <summary>Chapas e barras da ligação escolhida para a vista 3D.</summary>
    [ObservableProperty]
    private ConnectionPieces _pieces = ConnectionPieces.Empty;

    public bool HasSelected => Selected is not null;

    private SteelConnection? Current => Selected is { } r ? _document.Connections.FirstOrDefault(c => c.Id == r.Id) : null;

    /// <summary>Relê as ligações do documento e a seleção da janela principal.</summary>
    public void Refresh(ModelDocument d, SelectionSet selection)
    {
        _document = d;
        _selection = selection;
        var keep = Selected?.Id;
        Rows.Clear();
        foreach (var c in d.Connections.OrderBy(c => c.Id))
            Rows.Add(new ConnectionRow(c.Id, _l.Format("connections.row", c.Id, c.Node, _l["connections.kind." + KindOf(c)], c.SupportedMember, c.SupportingMember)));
        Selected = Rows.FirstOrDefault(r => r.Id == keep) ?? Rows.FirstOrDefault();
        SelectionHint = Pair() is { } p ? _l.Format("connections.selection", p.Supported, p.Supporting, p.Node) : _l["connections.selection.none"];
    }

    partial void OnSelectedChanged(ConnectionRow? value)
    {
        CheckResult = "";
        Error = "";
        Load(Current);
    }

    private void Load(SteelConnection? c)
    {
        Fields.Clear();
        Pieces = PiecesOf(c);
        if (c is null)
        {
            Members = "";
            return;
        }

        _loading = true;
        Kind = Kinds.First(k => k.Value == KindOf(c));
        Face = Faces.First(f => f.Value == c.Face);
        _loading = false;
        Members = _l.Format("connections.members", c.SupportedMember, c.SupportingMember, c.Node);
        foreach (var (key, value) in ConnectionForm.Flatten(c, _l.Culture))
            Fields.Add(new ConnectionField(key, Label(key), value));
    }

    private bool _loading;

    // Trocar o tipo da ligação escolhida recomeça dos valores iniciais do tipo novo.
    partial void OnKindChanged(Choice<string>? value)
    {
        if (_loading || value is null || Current is not { } c || KindOf(c) == value.Value)
            return;
        Execute(() => ConnectionEdits.Replace(ConnectionForm.Initial(ModelBridge.ToModel(_document), value.Value, c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face)));
    }

    partial void OnFaceChanged(Choice<SupportFace>? value)
    {
        if (!_loading && value is not null && Current is { } c && c.Face != value.Value)
            Execute(() => ConnectionEdits.Replace(Build(c, c.SupportingMember, c.SupportedMember, value.Value)));
    }

    private string Label(string key)
    {
        var (group, name) = (key[..key.IndexOf('.')], key[(key.IndexOf('.') + 1)..]);
        return $"{_l["connections.group." + group]} · {_l["connections.field." + name]}";
    }

    // Tipo, face e papéis mudam a ligação gravada; as medidas digitadas só entram pelo Aplicar.
    private SteelConnection Build(SteelConnection c, int supporting, int supported, SupportFace face, bool typed = false) =>
        ConnectionForm.Build(KindOf(c), c.Id, c.Node, supporting, supported, face,
            typed ? Fields.ToDictionary(f => f.Key, f => f.Text) : ConnectionForm.Flatten(c, _l.Culture).ToDictionary(x => x.Key, x => x.Value));

    /// <summary>Peças pelo modelo pronto da ligação (<see cref="ConnectionTemplates.ToGeneric"/>) e trechos das barras no nó.</summary>
    private ConnectionPieces PiecesOf(SteelConnection? c)
    {
        if (c is null)
            return ConnectionPieces.Empty;
        try
        {
            var model = ModelBridge.ToModel(_document);
            var generic = c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c);
            var node = model.Nodes.First(n => n.Id == c.Node);
            var at = new Vector3(node.X, node.Y, node.Z);
            var stubs = model.Members.Where(m => m.Id == c.SupportedMember || m.Id == c.SupportingMember).Select(m =>
            {
                var other = m.Start.Id == c.Node ? m.End : m.Start;
                var axis = new Vector3(other.X, other.Y, other.Z) - at;
                return (at, at + axis * Math.Min(1, StubLength / Math.Max(axis.Length, 1e-9)));
            }).ToList();
            return new ConnectionPieces(ConnectionGeometry.Plates(model, generic), stubs);
        }
        catch (ArgumentException)
        {
            return ConnectionPieces.Empty;
        }
    }

    /// <summary>Quanto de cada barra aparece na vista 3D, a partir do nó (m).</summary>
    private const double StubLength = 0.6;

    internal static string KindOf(SteelConnection c) => c switch
    {
        ShearPlateConnection => "shearPlate",
        DoubleAngleConnection => "doubleAngle",
        EndPlateConnection => "endPlate",
        _ => "generic",
    };

    /// <summary>Duas barras selecionadas com um nó em comum: a mais vertical apoia; com as duas deitadas, a mais longa.</summary>
    private (int Node, int Supporting, int Supported)? Pair()
    {
        if (_selection.Members.Count != 2)
            return null;
        var ms = _selection.Members.Select(id => _document.Members.TryGetValue(id, out var m) ? m : null).ToList();
        if (ms.Any(m => m is null))
            return null;
        var (a, b) = (ms[0]!, ms[1]!);
        var shared = new[] { a.Start.Id, a.End.Id }.Intersect(new[] { b.Start.Id, b.End.Id }).ToList();
        if (shared.Count != 1)
            return null;
        double Vertical(Member m) => Math.Abs(m.End.Z - m.Start.Z) / Math.Max(1e-9, Length(m));
        var supportingFirst = Math.Abs(Vertical(a) - Vertical(b)) > 1e-6 ? Vertical(a) > Vertical(b) : Length(a) >= Length(b);
        var (s, d) = supportingFirst ? (a, b) : (b, a);
        return (shared[0], s.Id, d.Id);
    }

    private static double Length(Member m) =>
        Math.Sqrt(Math.Pow(m.End.X - m.Start.X, 2) + Math.Pow(m.End.Y - m.Start.Y, 2) + Math.Pow(m.End.Z - m.Start.Z, 2));

    /// <summary>Nova ligação do tipo escolhido nas duas barras selecionadas, com os valores iniciais.</summary>
    [RelayCommand]
    private void Create()
    {
        Error = "";
        if (Pair() is not { } p)
        {
            Error = _l["connections.selection.none"];
            return;
        }

        if (ConnectionEdits.Problem(_document, p.Node, p.Supporting, p.Supported) is { } problem)
        {
            Error = problem;
            return;
        }

        var supporting = _document.Members[p.Supporting];
        var vertical = Math.Abs(supporting.End.Z - supporting.Start.Z) > 0.5 * Length(supporting);
        var face = vertical ? SupportFace.ColumnFlange : SupportFace.GirderWeb;
        var id = ConnectionEdits.NextId(_document);
        var kind = face == SupportFace.GirderWeb && NewKind?.Value == "endPlate" ? "shearPlate" : NewKind?.Value ?? "shearPlate";
        if (Execute(() => ConnectionEdits.Add(ConnectionForm.Initial(ModelBridge.ToModel(_document), kind, id, p.Node, p.Supporting, p.Supported, face))))
            Selected = Rows.FirstOrDefault(r => r.Id == id);
    }

    /// <summary>Troca qual barra apoia e qual é apoiada.</summary>
    [RelayCommand]
    private void Swap()
    {
        if (Current is { } c)
            Execute(() => ConnectionEdits.Replace(Build(c, c.SupportedMember, c.SupportingMember, c.Face)));
    }

    /// <summary>Grava os campos digitados.</summary>
    [RelayCommand]
    private void Apply()
    {
        if (Current is { } c)
            Execute(() => ConnectionEdits.Replace(Build(c, c.SupportingMember, c.SupportedMember, c.Face, typed: true)));
    }

    [RelayCommand]
    private void Delete()
    {
        if (Current is { } c)
            Execute(() => ConnectionEdits.Remove([c.Id]));
    }

    /// <summary>Verifica a ligação escolhida para a cortante digitada (kN).</summary>
    [RelayCommand]
    private void Check()
    {
        Error = "";
        CheckResult = "";
        if (Current is not { } c)
            return;
        if (!double.TryParse(Shear.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v) || v < 0)
        {
            Error = _l["connections.error.shear"];
            return;
        }

        var (trail, problem) = ConnectionChecks.Check(ModelBridge.ToModel(_document), c, v);
        if (problem is not null)
        {
            Error = problem;
            return;
        }

        var verdict = trail!.All().LastOrDefault(s => s.Verdict is not null)?.Verdict;
        var worst = trail.All().Where(s => s.Verdict is not null).Select(s => s.Verdict!).MaxBy(x => x.Utilization) ?? verdict;
        var head = worst is null ? "" : _l.Format(worst.Ok ? "connections.check.ok" : "connections.check.fail", worst.Utilization.ToString("0.00", _l.Culture));
        CheckResult = head + Environment.NewLine + trail.ToText();
    }

    /// <summary>Roda a edição; erro de validação da ligação vira mensagem.</summary>
    private bool Execute(Func<EditCommand> make)
    {
        Error = "";
        try
        {
            _run(make());
            return true;
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            Error = e.Message;
            return false;
        }
    }
}
