using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.App.ViewModels;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using NodeDisplacement = Reacao.Solver.NodeDisplacement;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>Ligação na lista da janela.</summary>
public sealed record ConnectionRow(int Id, string Label, string Kind = "generic");

/// <summary>Aproveitamento de uma peça da ligação (o maior dos passos dela) e quantas verificações entraram.</summary>
public sealed record ConnectionPartRow(int Part, string Piece, string Utilization, bool Ok, int Count);

/// <summary>Uma verificação da ligação pelos esforços do modelo: título da trilha, aproveitamento e se atende.</summary>
public sealed record ConnectionCheckRow(string Title, string Utilization, bool Ok, string Check = "");

/// <summary>Uma verificação da última conta, como na lista de verificações dos programas de ligação: peça, aproveitamento (%) e o que se verificou.</summary>
public sealed record ConnectionVerificationRow(int Part, string Piece, string Utilization, string Title, bool Ok);

/// <summary>Uma peça nos elementos finitos: maior von Mises (MPa) e o valor que decide (σ/f_y ou ε̄p em %).</summary>
public sealed record FemPartRow(string Piece, string Stress, string Value, bool Ok);

/// <summary>Um modelo pronto da biblioteca para a ligação escolhida (8.7c), na ordem da compatibilidade.</summary>
public sealed record LibraryRow(string Label, string Status, bool Fits, SteelConnection? Connection, string Kind = "shearPlate", bool IsHeader = false)
{
    public bool IsItem => !IsHeader;
}

/// <summary>Esforços na ponta de uma barra da ligação numa combinação (kN e kN·m, eixos locais da barra).</summary>
public sealed partial class ConnectionForceRow(int member, string combination, string n, string vy, string vz, string t, string my, string mz) : ObservableObject
{
    [ObservableProperty] private int _member = member;
    [ObservableProperty] private string _combination = combination;
    [ObservableProperty] private string _n = n;
    [ObservableProperty] private string _vy = vy;
    [ObservableProperty] private string _vz = vz;
    [ObservableProperty] private string _t = t;
    [ObservableProperty] private string _my = my;
    [ObservableProperty] private string _mz = mz;

    /// <summary>Aproveitamento da ligação com esta linha ("—" se a linha não é da barra apoiada ou ainda não verificou).</summary>
    [ObservableProperty] private string _utilization = "";
    [ObservableProperty] private bool _ok = true;
}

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
    private readonly Func<ResultSet> _results;
    private readonly Func<string, Task<string?>>? _pickSave;
    private ModelDocument _document = new();
    private SelectionSet _selection = SelectionSet.Empty;

    /// <param name="results">Último resultado da análise, para verificar pelas combinações do modelo.</param>
    /// <param name="pickSave">Escolhe onde gravar o memorial (nome sugerido → caminho, nulo se cancelar).</param>
    public ConnectionsViewModel(Localizer l, Action<EditCommand> run, Func<ResultSet>? results = null, Func<string, Task<string?>>? pickSave = null)
    {
        _pickSave = pickSave;
        _l = l;
        _run = run;
        _results = results ?? (() => ResultSet.Empty);
        Kinds = new[] { "shearPlate", "doubleAngle", "endPlate" }.Select(k => new Choice<string>(l["connections.kind." + k], k)).ToList();
        Faces = Enum.GetValues<SupportFace>().Select(f => new Choice<SupportFace>(l["connections.face." + f], f)).ToList();
        NewKinds = [.. Kinds, .. new[] { "columnBase", "splice" }.Select(k => new Choice<string>(l["connections.kind." + k], k))];
        NewKind = Kinds[0];
        ForceChoice = ForceFilters[0];
    }

    public IReadOnlyList<Choice<string>> Kinds { get; }

    /// <summary>Tipos para criar: os de viga em apoio, a base de pilar (uma barra que nasce num apoio) e a emenda (duas barras no nó).</summary>
    public IReadOnlyList<Choice<string>> NewKinds { get; }

    public IReadOnlyList<Choice<SupportFace>> Faces { get; }

    public ObservableCollection<ConnectionRow> Rows { get; } = [];

    public ObservableCollection<ConnectionField> Fields { get; } = [];

    /// <summary>Modelos prontos para a ligação escolhida (<see cref="ConnectionLibrary.Options"/>).</summary>
    public ObservableCollection<LibraryRow> Library { get; } = [];

    // Grupo de cada ligação da última geração (mesmos perfis, face e tipo); só nesta sessão.
    /// <summary>Grupo de cada ligação: ligações iguais (<see cref="ConnectionEdits.Key"/>), refeito a cada mudança.</summary>
    private readonly Dictionary<int, int> _groups = [];

    /// <summary>
    /// A mudança na ligação escolhida vale também para as iguais a ela (mesmo tipo, medidas e perfis), cada uma no seu
    /// nó, como nos grupos de ligações do CYPE Connect. Desmarcado, a ligação sai do grupo.
    /// </summary>
    [ObservableProperty]
    private bool _applyToAlike = true;

    /// <summary>Quantas outras ligações são iguais à escolhida.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AlikeText), nameof(HasAlike))]
    private int _alikeCount;

    public bool HasAlike => AlikeCount > 0;

    public string AlikeText => _l.Format("connections.alike", AlikeCount);

    [ObservableProperty]
    private string _status = "";

    /// <summary>Depois de Gerar: ligações que contradizem as pontas das barras no cálculo (ConnectionGenerator.Mismatches).</summary>
    [ObservableProperty]
    private string _warning = "";

    /// <summary>Operações da ligação genérica equivalente (chapas, parafusos, soldas, cortes), na ordem.</summary>
    public ObservableCollection<OperationRow> Operations { get; } = [];

    /// <summary>Propriedades da operação escolhida na árvore.</summary>
    public ObservableCollection<OperationField> OperationFields { get; } = [];

    public bool HasOperation => OperationFields.Count > 0;

    public bool ShowConnectionProperties => HasSelected && !HasOperation;

    /// <summary>Verificações da ligação escolhida pelos esforços do modelo.</summary>
    public ObservableCollection<ConnectionCheckRow> ModelChecks { get; } = [];

    [ObservableProperty]
    private string _modelCheckHeader = "";

    /// <summary>
    /// A rigidez de cada ligação gravada entra na análise como mola na ponta da barra apoiada (8.3,
    /// <see cref="AnalysisRunner.UseConnectionStiffness"/>); desmarcado, valem as liberações lançadas. Vale até fechar o programa.
    /// </summary>
    public bool UseStiffness
    {
        get => AnalysisRunner.UseConnectionStiffness;
        set
        {
            if (AnalysisRunner.UseConnectionStiffness == value)
                return;
            AnalysisRunner.UseConnectionStiffness = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Esforços nas pontas das barras no nó (<see cref="ConnectionForces.At"/>), pelo filtro escolhido.</summary>
    public ObservableCollection<ConnectionForceRow> EndForces { get; } = [];

    public IReadOnlyList<Choice<ForceFilter>> ForceFilters => _forceFilters ??=
        [new(_l["connections.forces.extremes"], Reacao.Connections.Design.ForceFilter.Extremes), new(_l["connections.forces.all"], Reacao.Connections.Design.ForceFilter.All)];

    private IReadOnlyList<Choice<ForceFilter>>? _forceFilters;

    [ObservableProperty]
    private Choice<ForceFilter>? _forceChoice;

    /// <summary>Valor mínimo do filtro (kN ou kN·m; vazio = 0): esforço menor que ele não escolhe combinação.</summary>
    [ObservableProperty]
    private string _forceMinimum = "";

    partial void OnForceMinimumChanged(string value)
    {
        if (EndForces.Count > 0)
            CheckModel();
    }

    partial void OnForceChoiceChanged(Choice<ForceFilter>? value)
    {
        if (EndForces.Count > 0)
            CheckModel();
    }

    [ObservableProperty]
    private Choice<string>? _newKind;

    /// <summary>Linha digitada de esforços na ponta da barra apoiada (8.7a), para editar ou somar às do modelo.</summary>
    [RelayCommand]
    private void AddForce()
    {
        if (Current is { } c)
            EndForces.Add(new ConnectionForceRow(c.SupportedMember, _l.Format("connections.forces.typed", EndForces.Count + 1), "0", "0", "0", "0", "0", "0"));
    }

    /// <summary>
    /// Cola linhas de planilha na tabela de esforços: por linha, separadas por tabulação ou ponto e vírgula, combinação, N,
    /// Vy, Vz, T, My e Mz, com o número da barra antes se houver oito colunas (sem ele, a barra apoiada). A primeira linha
    /// sem números (cabeçalho) fica de fora. Devolve quantas linhas entraram.
    /// </summary>
    public int PasteForces(string text)
    {
        Error = "";
        if (Current is not { } c)
            return 0;
        var rows = new List<ConnectionForceRow>();
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var (line, index) in lines.Select((x, i) => (x, i)))
        {
            var cells = line.Split(line.Contains('\t') ? '\t' : ';').Select(x => x.Trim()).ToArray();
            var member = c.SupportedMember;
            if (cells.Length == 8 && int.TryParse(cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m))
            {
                member = m;
                cells = cells[1..];
            }

            if (cells.Length != 7 || cells[1..].Any(x => ParseForce(x) is null))
            {
                if (index == 0 && cells[1..].All(x => ParseForce(x) is null))
                    continue; // cabeçalho
                Error = _l.Format("connections.error.paste", line);
                return 0;
            }

            if (member != c.SupportedMember && member != c.SupportingMember)
            {
                Error = _l.Format("connections.error.pasteMember", member);
                return 0;
            }

            string F(string x) => ParseForce(x)!.Value.ToString("0.0##", _l.Culture);
            rows.Add(new ConnectionForceRow(member, cells[0], F(cells[1]), F(cells[2]), F(cells[3]), F(cells[4]), F(cells[5]), F(cells[6])));
        }

        foreach (var r in rows)
            EndForces.Add(r);
        Status = _l.Format("connections.paste.done", rows.Count);
        return rows.Count;
    }

    // Vírgula ou ponto decimal, como vem do Excel em português ou em inglês.
    private static double? ParseForce(string text) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    [RelayCommand]
    private void RemoveForce(ConnectionForceRow? row)
    {
        if (row is not null)
            EndForces.Remove(row);
    }

    /// <summary>
    /// Verifica a ligação com cada linha da tabela de esforços (as do modelo, editadas, e as digitadas): a cortante na
    /// alma da barra apoiada (Vz ou Vy, pelo eixo da seção) vai a <see cref="ConnectionChecks.Check"/>; a linha de maior
    /// aproveitamento governa e mostra as verificações e a trilha.
    /// </summary>
    [RelayCommand]
    private void CheckForces()
    {
        Error = "";
        ModelChecks.Clear();
        ClearParts();
        ModelCheckHeader = "";
        CheckResult = "";
        if (Current is not { } c)
            return;
        var model = ModelBridge.ToModel(_document);
        var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        var rows = EndForces.Where(r => r.Member == c.SupportedMember).ToList();
        foreach (var r in EndForces)
            r.Utilization = "—";
        if (beam is null || rows.Count == 0)
        {
            Error = _l["connections.error.noForces"];
            return;
        }

        (ConnectionForceRow Row, double Shear, CalcStep Trail, double U)? governing = null;
        foreach (var r in rows)
        {
            var text = beam.Section.AxisOnLocalY == SectionAxis.Y ? r.Vy : r.Vz;
            if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v))
            {
                Error = _l.Format("connections.error.forceRow", r.Combination);
                return;
            }

            // N também (a chapa de cisalhamento lê): vazio conta como zero, mas texto inválido não pode sumir da verificação.
            var n = 0.0;
            if (r.N.Trim().Length > 0 && (!double.TryParse(r.N.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out n) || !double.IsFinite(n)))
            {
                Error = _l.Format("connections.error.forceRow", r.Combination);
                return;
            }

            var (trail, problem) = ConnectionChecks.Check(model, c, Math.Abs(v), Math.Abs(n));
            if (problem is not null)
            {
                Error = problem;
                return;
            }

            var worst = trail!.All().Where(x => x.Verdict is not null).Select(x => x.Verdict!).MaxBy(x => x.Utilization);
            var u = worst?.Utilization ?? 0;
            r.Utilization = u.ToString("0.00", _l.Culture);
            r.Ok = worst?.Ok ?? true;
            if (governing is null || u > governing.Value.U)
                governing = (r, Math.Abs(v), trail, u);
        }

        var g = governing!.Value;
        var steps = g.Trail.All().Where(x => x.Verdict is not null).ToList();
        foreach (var x in steps)
            ModelChecks.Add(new ConnectionCheckRow(x.Title, x.Verdict!.Utilization.ToString("0.00", _l.Culture), x.Verdict.Ok));
        ModelCheckHeader = _l.Format(g.Row.Ok ? "connections.model.ok" : "connections.model.fail",
            g.Row.Combination, g.Shear.ToString("0.0", _l.Culture), g.U.ToString("0.00", _l.Culture));
        CheckResult = g.Trail.ToText();
        ShowParts(c, g.Trail);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    [NotifyPropertyChangedFor(nameof(ShowConnectionProperties))]
    private ConnectionRow? _selected;

    [ObservableProperty]
    private Choice<string>? _kind;

    /// <summary>Nome do tipo da escolhida, mostrado no lugar da lista quando ela não troca de tipo aqui (base, emenda, genérica).</summary>
    [ObservableProperty]
    private string _kindText = "";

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

    /// <summary>Resultado da última conta de elementos finitos da ligação escolhida (8.6a, ADR 0162).</summary>
    [ObservableProperty]
    private string _femResult = "";

    /// <summary>Conta de elementos finitos em andamento (segundos a dezenas de segundos, fora do fio da tela).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FemStiffnessCommand), nameof(FemStressCommand), nameof(FemPlasticCommand), nameof(FemBucklingCommand))]
    private bool _femBusy;

    /// <summary>Linha da tabela de esforços cuja combinação vai aos elementos finitos; nula = a primeira da barra apoiada.</summary>
    [ObservableProperty]
    private ConnectionForceRow? _femRow;

    /// <summary>Peças da última conta de tensões ou plástica, da mais solicitada para a menos.</summary>
    public ObservableCollection<FemPartRow> FemParts { get; } = [];

    /// <summary>Chapas e barras da ligação escolhida para a vista 3D.</summary>
    [ObservableProperty]
    private ConnectionPieces _pieces = ConnectionPieces.Empty;

    public bool HasSelected => Selected is not null;

    private SteelConnection? Current => Selected is { } r ? _document.Connections.FirstOrDefault(c => c.Id == r.Id) : null;

    /// <summary>Relê as ligações do documento e a seleção da janela principal.</summary>
    public void Refresh(ModelDocument d, SelectionSet selection)
    {
        if (!ReferenceEquals(d, _document))
        {
            Status = ""; // o aviso da última ação não vale para o documento novo (desfazer, outra janela)
            Regroup(d);
        }

        var selectionChanged = !Equals(selection, _selection);
        _document = d;
        _selection = selection;
        var keep = Selected?.Id;
        // Nó escolhido na estrutura com ligação: a lista vai a ela (a escolhida fica, se já está num dos nós).
        var kept = d.Connections.FirstOrDefault(c => c.Id == keep);
        if (selectionChanged && selection.Nodes.Count > 0 && (kept is null || !selection.Nodes.Contains(kept.Node))
            && d.Connections.FirstOrDefault(c => selection.Nodes.Contains(c.Node)) is { } at)
            keep = at.Id;
        Rows.Clear();
        foreach (var c in d.Connections.OrderBy(c => c.Id))
            Rows.Add(new ConnectionRow(c.Id, _l.Format("connections.row", c.Id, c.Node, KindName(c), c.SupportedMember, c.SupportingMember)
                + (_groups.TryGetValue(c.Id, out var g) ? _l.Format("connections.row.group", g) : ""), SketchOf(c)));
        Selected = Rows.FirstOrDefault(r => r.Id == keep) ?? Rows.FirstOrDefault();
        CountAlike();
        SelectionHint = Pair() is { } p ? _l.Format("connections.selection", p.Supported, p.Supporting, p.Node)
            : selection.Nodes.Count > 0 ? _l.Format("connections.selection.nodes", string.Join(", ", selection.Nodes))
            : _l["connections.selection.none"];
    }

    /// <summary>Vista 3D da estrutura inteira para escolher as barras (um ViewDocumentViewModel da janela principal).</summary>
    public object? Structure { get; set; }

    /// <summary>Mostra a estrutura em vez da ligação, para escolher as barras da nova ligação.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowConnection3d))]
    [NotifyPropertyChangedFor(nameof(ShowStructureView))]
    private bool _showStructure;

    public bool ShowConnection3d => HasSelected && !ShowStructure && !ShowProjectBoard;

    private void CountAlike() =>
        AlikeCount = Selected is { } r && _groups.TryGetValue(r.Id, out var g) ? _groups.Count(x => x.Value == g) - 1 : 0;

    partial void OnSelectedChanged(ConnectionRow? value)
    {
        CountAlike();
        if (value is not null)
            ShowStructure = false;
        OnPropertyChanged(nameof(ShowConnection3d));
        CheckResult = "";
        FemResult = "";
        FemParts.Clear();
        _femView = null;
        FemMap = "";
        Error = "";
        EndForces.Clear();
        ModelChecks.Clear();
        ClearParts();
        ModelCheckHeader = "";
        Load(Current);
        // Volta o resultado por peça (tabela e cores) da última conta desta ligação, se ela não mudou desde então.
        if (Current is { } c && _lastChecks.TryGetValue(c.Id, out var last) && ReferenceEquals(last.Of, c))
            ShowChecks(c, last.Checks);
    }

    /// <summary>Última verificação por peça de cada ligação (pelo número), com a ligação como estava: trocar de ligação não apaga as cores.</summary>
    private readonly Dictionary<int, (SteelConnection Of, IReadOnlyList<PartCheck> Checks)> _lastChecks = [];

    private void Load(SteelConnection? c)
    {
        Fields.Clear();
        Library.Clear();
        // Agrupada por classe (viga–pilar, viga–viga, emendas…), com o título de cada uma (João, 22/12).
        foreach (var group in LibraryOf(c).GroupBy(r => ConnectionSketch.ClassOf(r.Kind)).OrderBy(g => Array.IndexOf(ConnectionSketch.Groups, g.Key)))
        {
            Library.Add(new LibraryRow(_l["connections.class." + group.Key], "", false, null, "", IsHeader: true));
            foreach (var row in group)
                Library.Add(row);
        }
        Pieces = PiecesOf(c);
        LoadOperations(c);
        LoadMemberModels(c);
        if (c is null)
        {
            Members = "";
            return;
        }

        _loading = true;
        Kind = Kinds.FirstOrDefault(k => k.Value == KindOf(c)); // base, emenda e genérica não trocam de tipo aqui
        KindText = KindName(c); // e a lista vazia dava a impressão de ligação sem tipo: mostra o nome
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
        if (_loading || value is null || Current is not { } c || KindOf(c) == value.Value || c is ColumnBaseConnection or SpliceConnection)
            return;
        ReplaceCurrent(() => ConnectionForm.Initial(ModelBridge.ToModel(_document), value.Value, c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face));
    }

    partial void OnFaceChanged(Choice<SupportFace>? value)
    {
        if (!_loading && value is not null && Current is { } c && c.Face != value.Value)
            ReplaceCurrent(() => Build(c, c.SupportingMember, c.SupportedMember, value.Value));
    }

    private string Label(string key)
    {
        var (group, name) = (key[..key.IndexOf('.')], key[(key.IndexOf('.') + 1)..]);
        return $"{_l["connections.group." + group]} · {_l["connections.field." + name]}";
    }

    // Tipo, face e papéis mudam a ligação gravada; as medidas digitadas só entram pelo Aplicar.
    private SteelConnection Build(SteelConnection c, int supporting, int supported, SupportFace face, bool typed = false) =>
        ConnectionForm.Build(KindOf(c), c.Id, c.Node, supporting, supported, face,
            typed ? Fields.ToDictionary(f => f.Key, f => f.Text) : ConnectionForm.Flatten(c, _l.Culture).ToDictionary(x => x.Key, x => x.Value),
            (key, text) => _l.Format("connections.error.value", Label(key), text));

    /// <summary>Peças pelo modelo pronto da ligação (<see cref="ConnectionTemplates.ToGeneric"/>): chapas, barras com o perfil e parafusos.</summary>
    private ConnectionPieces PiecesOf(SteelConnection? c)
    {
        if (c is null)
            return ConnectionPieces.Empty;
        try
        {
            var model = ModelBridge.ToModel(_document);
            var generic = Active(c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c));
            var node = model.Nodes.First(n => n.Id == c.Node);
            var at = new Vector3(node.X, node.Y, node.Z);
            var profiles = ConnectionGeometry.Members(model, generic, StubLength);
            // Barra sem perfil I de catálogo fica como eixo.
            var stubs = model.Members.Where(m => (m.Id == c.SupportedMember || m.Id == c.SupportingMember) && profiles.All(p => p.Part != -m.Id)).Select(m =>
            {
                var other = m.Start.Id == c.Node ? m.End : m.Start;
                var axis = new Vector3(other.X, other.Y, other.Z) - at;
                return (at, at + axis * Math.Min(1, StubLength / Math.Max(axis.Length, 1e-9)));
            }).ToList();
            return new ConnectionPieces(ConnectionGeometry.Plates(model, generic), stubs)
            {
                Steel = [.. profiles, .. ConnectionGeometry.Bolts(model, generic)],
                Welds = ConnectionGeometry.Welds(model, generic),
            };
        }
        catch (ArgumentException)
        {
            return ConnectionPieces.Empty;
        }
    }

    /// <summary>Resultado por peça da última verificação (<see cref="ConnectionParts.ByPart"/>), da mais solicitada para a menos.</summary>
    public ObservableCollection<ConnectionPartRow> PartResults { get; } = [];

    /// <summary>Passos com veredito da última verificação, por peça (<see cref="ConnectionParts.ByPart"/>).</summary>
    private IReadOnlyList<PartCheck> _partChecks = [];

    /// <summary>Maior aproveitamento por tipo de peça (chapas, parafusos, soldas, barras) da última verificação.</summary>
    public ObservableCollection<ConnectionCheckRow> TypeMaxima { get; } = [];

    /// <summary>Verificações da peça escolhida na aba Resultados.</summary>
    public ObservableCollection<ConnectionCheckRow> PartSteps { get; } = [];

    /// <summary>Peça escolhida na aba Resultados: lista as verificações dela e a destaca na vista 3D.</summary>
    [ObservableProperty]
    private ConnectionPartRow? _selectedPart;

    partial void OnSelectedPartChanged(ConnectionPartRow? value)
    {
        PartSteps.Clear();
        foreach (var p in value is null ? Enumerable.Empty<PartCheck>() : _partChecks.Where(p => p.Part == value.Part).OrderByDescending(p => p.Utilization))
            PartSteps.Add(new ConnectionCheckRow(p.Title, Percent(p.Utilization), p.Ok));
        if (Pieces.Selected != value?.Part)
            Pieces = Pieces with { Selected = value?.Part };
        OnPropertyChanged(nameof(PickedPart));
    }

    private void ClearParts()
    {
        BaseWithLug = null;
        SelectedPart = null;
        PartResults.Clear();
        TypeMaxima.Clear();
        _partChecks = [];
        _allVerifications.Clear();
        Verifications.Clear();
    }

    /// <summary>Aproveitamento em porcentagem, como nas tabelas de resultados.</summary>
    private string Percent(double u) => double.IsFinite(u) ? (u * 100).ToString("0.0", _l.Culture) : "—";

    private readonly List<ConnectionVerificationRow> _allVerifications = [];

    /// <summary>Todas as verificações da última conta, da mais solicitada para a menos (ou só as não cumpridas).</summary>
    public ObservableCollection<ConnectionVerificationRow> Verifications { get; } = [];

    [ObservableProperty]
    private bool _onlyFailing;

    partial void OnOnlyFailingChanged(bool value) => RefreshVerifications();

    private void RefreshVerifications()
    {
        Verifications.Clear();
        foreach (var v in _allVerifications.Where(v => !OnlyFailing || !v.Ok))
            Verifications.Add(v);
    }

    /// <summary>Peça clicada na vista 3D (número da peça; nulo = clique no vazio): escolhe a linha dela na aba Resultados.</summary>
    public int? PickedPart
    {
        get => SelectedPart?.Part;
        set
        {
            SelectedPart = value is { } part ? PartResults.FirstOrDefault(p => p.Part == part) : null;
            OnPropertyChanged();
        }
    }

    /// <summary>Verificação escolhida na lista: destaca a peça dela na vista 3D.</summary>
    [ObservableProperty]
    private ConnectionVerificationRow? _selectedVerification;

    partial void OnSelectedVerificationChanged(ConnectionVerificationRow? value)
    {
        if (value is not null)
            SelectedPart = PartResults.FirstOrDefault(p => p.Part == value.Part);
    }

    /// <summary>Modo da janela, como nos programas de ligação: Modelo (operações e propriedades) ou Cálculo (cargas, contas e resultados).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModelMode))]
    private bool _isCalcMode;

    public bool IsModelMode => !IsCalcMode;

    [RelayCommand]
    private void ModelMode() => IsCalcMode = false;

    [RelayCommand]
    private void CalcMode() => IsCalcMode = true;

    /// <summary>No modo Cálculo, mostra a tabela de cargas no lugar dos resultados.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowResults))]
    private bool _showLoads;

    public bool ShowResults => !ShowLoads;

    /// <summary>Operação escolhida na árvore à esquerda: destaca a peça na vista 3D e mostra as propriedades dela.</summary>
    [ObservableProperty]
    private int _selectedOperation = -1;

    partial void OnSelectedOperationChanged(int value)
    {
        var row = value >= 0 && value < Operations.Count ? Operations[value] : null;
        Pieces = Pieces with { Selected = row?.Id };
        OperationFields.Clear();
        if (row is not null && Current is { } c && GenericOf(c)?.Operations.FirstOrDefault(o => o.Id == row.Id) is { } op)
            foreach (var f in OperationForm.Fields(op, _l))
                OperationFields.Add(f);
        OnPropertyChanged(nameof(HasOperation));
        OnPropertyChanged(nameof(ShowConnectionProperties));
    }

    private void LoadOperations(SteelConnection? c)
    {
        var keep = SelectedOperation;
        SelectedOperation = -1;
        Operations.Clear();
        if (c is not null && GenericOf(c) is { } g)
            foreach (var (op, text) in g.Operations.Zip(OperationsOf(c)))
                Operations.Add(new OperationRow(op.Id, OperationForm.NameOf(op, g.Operations, _l), text, op.Enabled, SetOperationEnabled));
        if (keep >= 0 && keep < Operations.Count)
            SelectedOperation = keep;
    }

    /// <summary>A ligação como genérica (os modelos prontos viram operações); nula se o modelo não a monta.</summary>
    private GenericConnection? GenericOf(SteelConnection c)
    {
        try
        {
            return c as GenericConnection ?? ConnectionTemplates.ToGeneric(ModelBridge.ToModel(_document), c);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Só as operações ligadas, para o 3D e as contas; sai também o que depende de uma peça desligada.</summary>
    private static GenericConnection Active(GenericConnection g)
    {
        if (g.Operations.All(o => o.Enabled))
            return g;
        var off = g.Operations.Where(o => !o.Enabled).Select(o => o.Id).ToHashSet();
        foreach (var o in g.Operations) // em ordem: quem depende vem depois da peça
            if (o switch
            {
                BoltOperation b => b.Parts.Any(off.Contains),
                AnchorOperation a => a.Parts.Any(off.Contains),
                WeldOperation w => off.Contains(w.Part) || !w.TargetIsMember && off.Contains(w.Target),
                HoleOperation h => off.Contains(h.Part),
                ContactOperation x => off.Contains(x.PartA) || off.Contains(x.PartB),
                _ => false,
            })
                off.Add(o.Id);
        return new GenericConnection(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, [.. g.Operations.Where(o => !off.Contains(o.Id))], g.OtherMembers)
        {
            MemberModels = g.MemberModels,
            Template = g.Template,
        };
    }

    /// <summary>
    /// Muda a lista de operações da ligação escolhida e grava; um modelo pronto passa a ser genérica (como no CYPE
    /// Connect, toda ligação é uma lista de operações). <paramref name="change"/> devolve a linha a escolher depois.
    /// </summary>
    private void EditOperations(Func<List<ConnectionOperation>, int> change)
    {
        if (Current is not { } c || GenericOf(c) is not { } g)
            return;
        var ops = g.Operations.ToList();
        int select;
        try
        {
            select = change(ops);
        }
        catch (FormatException e)
        {
            Error = e.Message;
            return;
        }

        // Nada mudou: a ligação fica como estava (a clássica não vira genérica).
        if (ops.SequenceEqual(g.Operations))
            return;

        if (ReplaceCurrent(() => new GenericConnection(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, ops, g.OtherMembers) { MemberModels = g.MemberModels, Template = g.Template }))
        {
            if (c is not GenericConnection)
                Status = string.Join(" ", new[] { _l["connections.op.toGeneric"], Status }.Where(x => x.Length > 0));
            Load(Current);
            SelectedOperation = Math.Min(select, Operations.Count - 1);
        }
    }

    private void SetOperationEnabled(int id, bool enabled)
    {
        if (Current is { } c && GenericOf(c)?.Operations.FirstOrDefault(o => o.Id == id) is { } op && op.Enabled != enabled)
            EditOperations(ops =>
            {
                var i = ops.FindIndex(o => o.Id == id);
                ops[i] = ops[i] with { Enabled = enabled };
                return i;
            });
    }

    /// <summary>Grava as propriedades digitadas da operação escolhida.</summary>
    [RelayCommand]
    private void ApplyOperation()
    {
        var at = SelectedOperation;
        if (at < 0 || at >= Operations.Count)
            return;
        var fields = OperationFields.ToList();
        EditOperations(ops =>
        {
            ops[at] = OperationForm.Apply(ops[at], fields, _l);
            return at;
        });
    }

    [RelayCommand]
    private void ClearOperation() => SelectedOperation = -1;

    [RelayCommand]
    private void MoveOperationUp() => MoveOperation(-1);

    [RelayCommand]
    private void MoveOperationDown() => MoveOperation(1);

    // Trocar de posição pode deixar uma peça antes da operação que a cria: a ligação recusa e o erro aparece.
    private void MoveOperation(int step)
    {
        var at = SelectedOperation;
        if (at < 0 || at + step < 0 || at + step >= Operations.Count)
            return;
        EditOperations(ops =>
        {
            (ops[at], ops[at + step]) = (ops[at + step], ops[at]);
            return at + step;
        });
    }

    [RelayCommand]
    private void DeleteOperation()
    {
        var at = SelectedOperation;
        if (at < 0 || at >= Operations.Count)
            return;
        EditOperations(ops =>
        {
            ops.RemoveAt(at);
            return at - 1;
        });
    }

    /// <summary>Agrupa os passos da trilha por peça, lista o maior aproveitamento de cada uma e pinta as peças na vista 3D.</summary>
    private void ShowParts(SteelConnection c, CalcStep trail)
    {
        ClearFem();
        ShowChecks(c, ConnectionParts.ByPart(c, trail));
    }

    /// <summary>Lista as verificações por peça (da trilha ou dos elementos finitos) na aba Resultados e pinta as peças na vista 3D.</summary>
    private void ShowChecks(SteelConnection c, IReadOnlyList<PartCheck> checks)
    {
        ClearParts();
        _lastChecks[c.Id] = (c, checks);
        var names = OperationLabels(c);
        _partChecks = checks;
        var parts = _partChecks.GroupBy(p => p.Part)
            .Select(g => (Part: g.Key, U: g.Max(p => p.Utilization), Ok: g.All(p => p.Ok), Count: g.Count()))
            .OrderByDescending(p => p.U).ToList();
        foreach (var p in parts)
        {
            var piece = p.Part < 0 ? _l.Format("connections.part.member", -p.Part)
                : p.Part == 0 ? _l["connections.part.whole"] : names.GetValueOrDefault(p.Part, p.Part.ToString(CultureInfo.InvariantCulture));
            PartResults.Add(new ConnectionPartRow(p.Part, piece, Percent(p.U), p.Ok, p.Count));
        }

        foreach (var x in _partChecks.OrderByDescending(x => x.Utilization))
            _allVerifications.Add(new ConnectionVerificationRow(x.Part, PartResults.First(r => r.Part == x.Part).Piece, Percent(x.Utilization), x.Title, x.Ok));
        RefreshVerifications();

        Pieces = Pieces with { Utilization = parts.ToDictionary(p => p.Part, p => p.U) };

        TypeMaxima.Clear();
        var kinds = PartKinds(c);
        foreach (var g in _partChecks.GroupBy(p => kinds.GetValueOrDefault(p.Part, p.Part < 0 ? "member" : "plate")).OrderBy(g => g.Key))
        {
            var worst = g.MaxBy(p => p.Utilization)!;
            TypeMaxima.Add(new ConnectionCheckRow(_l["connections.results.type." + g.Key], Percent(worst.Utilization), g.All(p => p.Ok), worst.Title));
        }
    }

    /// <summary>Tipo de cada peça pelo modelo pronto da ligação: "plate", "bolts", "weld" ou "member" (barra, id negativo).</summary>
    private Dictionary<int, string> PartKinds(SteelConnection c)
    {
        try
        {
            var generic = c as GenericConnection ?? ConnectionTemplates.ToGeneric(ModelBridge.ToModel(_document), c);
            return generic.Operations.ToDictionary(op => op.Id, op => op switch
            {
                BoltOperation => "bolts",
                AnchorOperation => "anchors",
                WeldOperation => "weld",
                _ => "plate",
            });
        }
        catch (ArgumentException)
        {
            return [];
        }
    }

    private Dictionary<int, string> OperationLabels(SteelConnection c)
    {
        try
        {
            var generic = c as GenericConnection ?? ConnectionTemplates.ToGeneric(ModelBridge.ToModel(_document), c);
            return generic.Operations.Zip(OperationsOf(c)).ToDictionary(x => x.First.Id, x => x.Second);
        }
        catch (ArgumentException)
        {
            return [];
        }
    }

    /// <summary>Uma linha por operação do modelo pronto da ligação, como a lista de operações do módulo.</summary>
    private IEnumerable<string> OperationsOf(SteelConnection? c)
    {
        if (c is null)
            return [];
        GenericConnection generic;
        try
        {
            generic = c as GenericConnection ?? ConnectionTemplates.ToGeneric(ModelBridge.ToModel(_document), c);
        }
        catch (ArgumentException)
        {
            return [];
        }

        string Mm(double m) => (m * 1000).ToString("0.#", _l.Culture);
        // Peça positiva é a operação pelo número (CHAPA1); barra entra como −id (formato 27). Positivo sem operação é barra (formato antigo).
        string Part(int id) => id > 0 && generic.Operations.FirstOrDefault(o => o.Id == id) is { } o
            ? OperationForm.NameOf(o, generic.Operations, _l) : _l.Format("connections.part.member", Math.Abs(id));
        return generic.Operations.Select(op => op switch
        {
            PlateOperation p => _l.Format("connections.op.plate", p.Id, Mm(p.Thickness), p.Steel, p.At.Member),
            BoltOperation b => _l.Format("connections.op.bolts", b.Id, b.Layout.Count, Mm(b.Layout.Diameter), b.Layout.Grade, string.Join(", ", b.Parts.Select(Part))),
            WeldOperation w => _l.Format(w.TargetIsMember ? "connections.op.weldMember" : "connections.op.weldPart", w.Id, Mm(w.Weld.Leg), w.Part, w.Target),
            CutOperation x => _l.Format("connections.op.cut", x.Id, x.Member, Mm(x.Distance)),
            ExtendOperation x => _l.Format("connections.op.extend", x.Id, x.Member, Mm(x.Distance)),
            _ => $"{op.Id}",
        });
    }

    /// <summary>Traz para a aba Cargas os esforços nas pontas das barras pelas combinações últimas do último resultado, sem verificar.</summary>
    [RelayCommand]
    private void FromModel()
    {
        Error = "";
        if (Current is not { } c)
            return;
        var set = _results();
        if (set.Model is null)
        {
            Error = _l["connections.error.noResults"];
            return;
        }

        var forces = new ResultDesignForces(set);
        if (!forces.Combinations.Any(x => x.Ultimate))
        {
            Error = _l["connections.error.noCombinations"];
            return;
        }

        FillForces(AnalysisRunner.WholeOf(set.Model!) ?? set.Model!, forces, c);
    }

    private void FillForces(StructuralModel model, ResultDesignForces forces, SteelConnection c)
    {
        EndForces.Clear();
        string F(double v) => v.ToString("0.0", _l.Culture);
        var minimum = double.TryParse(ForceMinimum.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && m > 0 ? m : 0;
        foreach (var e in ConnectionForces.At(model, forces, c, ForceChoice?.Value ?? ForceFilter.Extremes, minimum: minimum))
            EndForces.Add(new ConnectionForceRow(e.Member, e.Combination, F(e.Forces.N), F(e.Forces.Vy), F(e.Forces.Vz), F(e.Forces.T), F(e.Forces.My), F(e.Forces.Mz)));
    }

    /// <summary>
    /// Verifica a ligação escolhida na combinação última de maior cortante do último resultado
    /// (<see cref="ConnectionChecks.Run"/>) e lista o aproveitamento de cada verificação.
    /// </summary>
    [RelayCommand]
    private void CheckModel()
    {
        Error = "";
        ModelChecks.Clear();
        ClearParts();
        EndForces.Clear();
        ModelCheckHeader = "";
        if (Current is not { } c)
            return;
        var set = _results();
        if (set.Model is null)
        {
            Error = _l["connections.error.noResults"];
            return;
        }

        var forces = new ResultDesignForces(set);
        if (!forces.Combinations.Any(x => x.Ultimate))
        {
            Error = _l["connections.error.noCombinations"];
            return;
        }

        // Primeiro o cache do resultado (ligação que já estava no modelo analisado); senão, a ligação gerada depois do cálculo
        // é verificada no modelo do documento (as ligações não invalidam o resultado, CurrentResults; primeiro uso, 26/12).
        var model = ModelBridge.ToModel(_document);
        if ((forces.ConnectionChecks().FirstOrDefault(r => r.Connection == c)
                ?? ConnectionChecks.Run(model, forces).FirstOrDefault(r => r.Connection == c)) is not { } r)
        {
            Error = _l["connections.error.stale"];
            return;
        }

        FillForces(model, forces, c);

        if (r.Problem is not null || r.Trail is null)
        {
            Error = r.Problem ?? "";
            return;
        }

        var steps = r.Trail.All().Where(s => s.Verdict is not null).ToList();
        foreach (var s in steps)
            ModelChecks.Add(new ConnectionCheckRow(s.Title, s.Verdict!.Utilization.ToString("0.00", _l.Culture), s.Verdict.Ok));
        var worst = steps.Select(s => s.Verdict!).MaxBy(v => v.Utilization);
        ModelCheckHeader = _l.Format(worst is { Ok: false } ? "connections.model.fail" : "connections.model.ok",
            r.Combination ?? "", r.Shear.ToString("0.0", _l.Culture), (worst?.Utilization ?? 0).ToString("0.00", _l.Culture));
        CheckResult = r.Trail.ToText();
        ShowParts(c, r.Trail);
        if (c is ColumnBaseConnection b && SpliceBaseSizing.SuggestLug(AnalysisRunner.WholeOf(set.Model!) ?? set.Model!, forces, b) is { Lug: { } lug } need)
            BaseWithLug = SpliceBaseSizing.WithLug(b, lug, need.PlateThickness);
    }

    /// <summary>A base escolhida com o dente de cisalhamento que falta, depois de verificar; nulo quando não precisa.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAddLug))]
    private ColumnBaseConnection? _baseWithLug;

    public bool CanAddLug => BaseWithLug is not null;

    /// <summary>Grava o dente de cisalhamento sugerido (e a placa que ele pede) na base e, se marcado, nas iguais a ela.</summary>
    [RelayCommand]
    private void AddLug()
    {
        if (BaseWithLug is { } b && ReplaceCurrent(() => b))
            BaseWithLug = null;
    }

    /// <summary>Quanto de cada barra aparece na vista 3D, a partir do nó (m).</summary>
    private const double StubLength = 0.6;

    /// <summary>Chave do desenho: o modelo pronto de origem da genérica (formato 32), senão o tipo.</summary>
    internal static string SketchOf(SteelConnection c) => c is GenericConnection { Template: { } t } ? t : KindOf(c);

    /// <summary>Nome de tela do tipo: o do modelo pronto de origem, quando a janela o conhece; senão o do tipo.</summary>
    private string KindName(SteelConnection c) =>
        c is GenericConnection { Template: { } t } && (_l.Has("connections.template." + t) ? "connections.template." + t : "connections.classic." + t) is var key && _l.Has(key)
            ? _l[key] : _l["connections.kind." + KindOf(c)];

    internal static string KindOf(SteelConnection c) => c switch
    {
        ShearPlateConnection => "shearPlate",
        DoubleAngleConnection => "doubleAngle",
        EndPlateConnection => "endPlate",
        ColumnBaseConnection => "columnBase",
        SpliceConnection => "splice",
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
        // Nós escolhidos na estrutura: as ligações clássicas que faltam neles, pelo gerador (como no CYPE Connect).
        if (Pair() is null && _selection.Nodes.Count > 0)
        {
            GenerateAt(_selection.Nodes);
            return;
        }

        if (NewKind?.Value == "columnBase")
        {
            CreateBase();
            return;
        }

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
        if (kind == "splice")
            face = SupportFace.ColumnFlange; // a emenda não tem face
        if (Execute(() => ConnectionEdits.Add(ConnectionForm.Initial(ModelBridge.ToModel(_document), kind, id, p.Node, p.Supporting, p.Supported, face))))
            Selected = Rows.FirstOrDefault(r => r.Id == id);
    }

    /// <summary>Base de pilar na única barra selecionada, no nó de apoio em que ela nasce (formato 23).</summary>
    private void CreateBase()
    {
        if (_selection.Members.Count != 1 || !_document.Members.TryGetValue(_selection.Members.First(), out var column)
            || new[] { column.Start.Id, column.End.Id }.FirstOrDefault(_document.Supports.ContainsKey) is not (> 0 and var node))
        {
            Error = _l["connections.error.base"];
            return;
        }

        if (_document.Connections.Any(c => c is ColumnBaseConnection b && b.Node == node && b.Column == column.Id))
        {
            Error = _l.Format("connections.error.baseExists", node);
            return;
        }

        var id = ConnectionEdits.NextId(_document);
        if (Execute(() => ConnectionEdits.Add(ConnectionDefaults.ColumnBase(ModelBridge.ToModel(_document), id, node, column.Id))))
            Selected = Rows.FirstOrDefault(r => r.Id == id);
    }

    /// <summary>
    /// Gera as ligações que faltam em todos os nós do modelo (<see cref="ConnectionGenerator.Generate"/>), do tipo
    /// escolhido, num passo do desfazer, e numera os grupos de ligações iguais. Fora do fio da tela: o dimensionamento
    /// das rígidas pelos elementos finitos leva segundos num galpão inteiro.
    /// </summary>
    [RelayCommand]
    private async Task GenerateAsync()
    {
        (Error, Warning, Status) = ("", "", _l["connections.generate.running"]);
        var start = _document;
        var make = Maker(null);
        try
        {
            var made = await Task.Run(make);
            if (ReferenceEquals(start, _document))
                Finish(made, _document.Members.Count == 0 ? "connections.generate.empty"
                    : _document.Connections.Count == 0 ? "connections.generate.noClassic" : "connections.generate.none");
            else
                (Error, Status) = (_l["connections.generate.changed"], "");
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            (Error, Status) = (e.Message, "");
        }
    }

    /// <summary>Geração soldada (senão parafusada), como pede a tela de gerar ligações (João, 21/12).</summary>
    [ObservableProperty]
    private bool _generateWelded;

    /// <summary>Geração rígida (chapa de extremidade no pilar), senão articulada.</summary>
    [ObservableProperty]
    private bool _generateRigid;

    private void GenerateAt(IReadOnlySet<int> nodes)
    {
        (Error, Warning) = ("", "");
        try
        {
            Finish(Maker(nodes)(), "connections.generate.noneAt");
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            Error = e.Message;
        }
    }

    /// <summary>A geração com o documento, as opções e o resultado de agora, para rodar em qualquer fio.</summary>
    private Func<GeneratedConnections> Maker(IReadOnlySet<int>? nodes)
    {
        // Com o último cálculo, cada ligação sai dimensionada pela cortante da combinação última que governa.
        var (document, set, preference) = (_document, _results(), new ConnectionPreference(GenerateWelded, GenerateRigid));
        return () => ConnectionGenerator.GeneratePreferred(ModelBridge.ToModel(document), preference,
            set.Model is null ? null : new ResultDesignForces(set), nodes: nodes);
    }

    private void Finish(GeneratedConnections made, string none)
    {
        if (made.Connections.Count == 0)
        {
            Status = _l[none];
            return;
        }

        if (Execute(() => ConnectionEdits.AddAll(made.Connections)))
        {
            Status = _l.Format("connections.generate.done", made.Connections.Count, made.Groups.Count);
            Warning = MismatchText(ModelBridge.ToModel(_document));
        }
    }

    /// <summary>
    /// Aviso das ligações que não batem com o modelo de cálculo: articulada em ponta contínua, rígida em ponta liberada e
    /// ponta contínua sem ligação. Uma linha por tipo, com os nós; vazio quando tudo bate.
    /// </summary>
    private string MismatchText(Reacao.Core.Model.StructuralModel model)
    {
        var lines = ConnectionGenerator.Mismatches(model, model.Connections)
            .GroupBy(m => m.Kind)
            .OrderBy(g => g.Key)
            .Select(g => _l.Format("connections.mismatch." + g.Key, g.Count(),
                string.Join(", ", g.Select(m => m.Node).Distinct().Order().Take(12)) + (g.Select(m => m.Node).Distinct().Count() > 12 ? "…" : "")));
        var text = string.Join("\n", lines);
        return text.Length == 0 ? "" : _l["connections.mismatch.title"] + "\n" + text;
    }

    /// <summary>Troca a ligação escolhida pelo modelo pronto da linha (com os valores iniciais dele).</summary>
    [RelayCommand]
    private void UseTemplate(LibraryRow? row)
    {
        if (row?.Connection is { } c && Current is not null)
            ReplaceCurrent(() => c);
    }

    /// <summary>Escolha automática: o primeiro modelo pronto que serve (<see cref="ConnectionLibrary.Best"/>).</summary>
    [RelayCommand]
    private void AutoTemplate()
    {
        if (Library.FirstOrDefault(r => r.Fits) is { } best)
            UseTemplate(best);
        else if (Current is not null)
            Error = _l["connections.library.none"];
    }

    /// <summary>Opções da biblioteca para a ligação, verificadas com a cortante digitada quando houver.</summary>
    private IEnumerable<LibraryRow> LibraryOf(SteelConnection? c)
    {
        if (c is null)
            return [];
        double? shear = double.TryParse(Shear.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : null;
        try
        {
            var model = ModelBridge.ToModel(_document);
            // Modelos prontos clássicos (ClassicTemplates, #560): os que servem na face, com o desenho de cada um.
            var classic = ClassicTemplates.Options(model, c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face)
                .Select(o => new LibraryRow(_l["connections.classic." + o.Kind],
                    _l[o.Rigid ? "connections.classic.rigid" : "connections.classic.pinned"] + " · " + _l[o.Welded ? "connections.classic.welded" : "connections.classic.bolted"],
                    true, o.Connection, o.Kind.ToString()));
            return ConnectionLibrary.Options(model, c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face, shear)
                .Select(o => o.Kind switch { ConnectionKind.DoubleAngle => "doubleAngle", ConnectionKind.EndPlate => "endPlate", _ => "shearPlate" } is var k
                    ? new LibraryRow(_l["connections.kind." + k],
                        o.Fits ? (o.Utilization is { } u ? _l.Format("connections.library.fitsU", u.ToString("0.00", _l.Culture)) : _l["connections.library.fits"]) : o.Reason ?? "",
                        o.Fits, o.Connection, k)
                    : null!)
                .Concat(classic)
                .ToList();
        }
        catch (ArgumentException)
        {
            return [];
        }
    }

    /// <summary>Troca qual barra apoia e qual é apoiada.</summary>
    [RelayCommand]
    private void Swap()
    {
        if (Current is { } c)
            ReplaceCurrent(() => Build(c, c.SupportedMember, c.SupportingMember, c.Face));
    }

    /// <summary>Grava os campos digitados.</summary>
    [RelayCommand]
    private void Apply()
    {
        if (Current is not { } c)
            return;
        // Campos como abertos: nada a gravar (a tela arredonda a 0,01 mm e reescreveria a ligação).
        var shown = c is GenericConnection ? null : ConnectionForm.Flatten(c, _l.Culture).ToDictionary(x => x.Key, x => x.Value);
        if (shown is not null && Fields.All(f => shown.TryGetValue(f.Key, out var t) && t == f.Text))
            return;
        ReplaceCurrent(() => Build(c, c.SupportingMember, c.SupportedMember, c.Face, typed: true));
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
        ClearParts();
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
        ShowParts(c, trail);
    }

    /// <summary>
    /// Memorial da última verificação da ligação escolhida, em texto: a ligação, o resumo (combinação que governa e
    /// aproveitamento) e a trilha completa com os itens da NBR 8800. Vazio quando ainda não verificou.
    /// </summary>
    public string Memorial()
    {
        if (Current is not { } c || string.IsNullOrWhiteSpace(CheckResult))
            return "";
        var label = Rows.FirstOrDefault(r => r.Id == c.Id)?.Label ?? c.Id.ToString(CultureInfo.InvariantCulture);
        var lines = new List<string> { _l.Format("connections.memorial.title", label), "" };
        if (ModelCheckHeader.Length > 0)
            lines.AddRange([ModelCheckHeader, ""]);
        lines.Add(CheckResult.TrimEnd());
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    /// <summary>Grava o memorial da última verificação num arquivo de texto.</summary>
    [RelayCommand]
    private async Task ExportMemorialAsync()
    {
        Error = "";
        var text = Memorial();
        if (text.Length == 0)
        {
            Error = _l["connections.error.noMemorial"];
            return;
        }

        if (_pickSave is null || await _pickSave(_l.Format("connections.memorial.file", Current!.Id)) is not { } path)
            return;
        try
        {
            await File.WriteAllTextAsync(path, text);
            Status = _l.Format("connections.memorial.saved", Path.GetFileName(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
        }
    }

    /// <summary>
    /// S_j,ini da ligação escolhida pela malha de cascas (<see cref="ConnectionFem.RotationalStiffness"/>) e a
    /// classificação da NBR 8800 (6.1.2), fora do fio da tela.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRunFem))]
    private async Task FemStiffnessAsync()
    {
        Error = "";
        FemResult = "";
        if (Current is not { } c)
            return;
        StructuralModel model;
        GenericConnection generic;
        try
        {
            model = ModelBridge.ToModel(_document);
            generic = Active(c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c));
        }
        catch (ArgumentException e)
        {
            Error = e.Message;
            return;
        }

        var document = _document;
        FemBusy = true;
        FemResult = _l["connections.fem.running"];
        try
        {
            var s = await Task.Run(() => ConnectionFem.RotationalStiffness(model, generic, MeshSize));
            if (FemIsStale(document, c))
                return;
            FemResult = _l.Format("connections.fem.stiffness", c.Id, s.Initial.ToString("N0", _l.Culture), _l["connections.fem.rigidity." + s.Rigidity]);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            FemResult = "";
            Error = e.Message;
        }
        finally
        {
            FemBusy = false;
        }
    }

    private bool CanRunFem() => !FemBusy;

    /// <summary>
    /// A conta leva de segundos a minutos: se nesse meio o usuário escolheu outra ligação ou mudou o modelo, os números não
    /// são da ligação na tela.
    /// </summary>
    private bool FemIsStale(ModelDocument document, SteelConnection c)
    {
        if (ReferenceEquals(document, _document) && Current?.Id == c.Id)
            return false;
        FemResult = _l["connections.fem.changed"];
        return true;
    }

    /// <summary>Malha da última conta: cascas, a fração que pinta cada uma, o deslocamento de cada nó e o nome do mapa.</summary>
    private (StructuralModel Mesh, Func<ShellElement, double> Fraction, Func<int, NodeDisplacement?> Displacement, string Label)? _femView;

    /// <summary>Mostra na vista 3D a malha de elementos finitos da última conta, pintada (desligado, voltam as peças).</summary>
    [ObservableProperty]
    private bool _showMesh = true;

    /// <summary>Desenha a malha deslocada, com a escala que leva o maior deslocamento a 5% do tamanho da ligação.</summary>
    [ObservableProperty]
    private bool _showDeformed;

    /// <summary>Nome do mapa da malha na vista 3D; vazio sem malha.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFemMap))]
    private string _femMap = "";

    public bool HasFemMap => FemMap.Length > 0;

    partial void OnShowMeshChanged(bool value) => ShowFem();

    partial void OnShowDeformedChanged(bool value) => ShowFem();

    private static double Length(NodeDisplacement d) => Math.Sqrt(d.Ux * d.Ux + d.Uy * d.Uy + d.Uz * d.Uz);

    private void SetFem(StructuralModel mesh, Func<ShellElement, double> fraction, Func<int, NodeDisplacement?> displacement, string label)
    {
        _femView = (mesh, fraction, displacement, label);
        ShowFem();
    }

    private void ClearFem()
    {
        _femView = null;
        ShowFem();
    }

    private void ShowFem()
    {
        if (_femView is not { } v || !ShowMesh)
        {
            if (Pieces.FemFaces is not null)
                Pieces = Pieces with { FemFaces = null };
            FemMap = "";
            return;
        }

        var nodes = v.Mesh.Shells.SelectMany(s => s.Nodes).Distinct().ToList();
        var scale = 0.0;
        if (ShowDeformed && nodes.Count > 0)
        {
            var big = nodes.Select(n => v.Displacement(n.Id) is { } d ? Length(d) : 0).Max();
            var size = Math.Sqrt(Math.Pow(nodes.Max(n => n.X) - nodes.Min(n => n.X), 2) + Math.Pow(nodes.Max(n => n.Y) - nodes.Min(n => n.Y), 2)
                + Math.Pow(nodes.Max(n => n.Z) - nodes.Min(n => n.Z), 2));
            scale = big > 0 ? 0.05 * size / big : 0;
        }

        Vector3 At(Node n) => v.Displacement(n.Id) is { } d && scale > 0
            ? new Vector3(n.X + scale * d.Ux, n.Y + scale * d.Uy, n.Z + scale * d.Uz) : new Vector3(n.X, n.Y, n.Z);
        Pieces = Pieces with
        {
            FemFaces = v.Mesh.Shells.Select(s => new FemFace(s.Nodes.Select(At).ToArray(), v.Fraction(s))).ToList(),
            Selected = null,
        };
        FemMap = v.Label;
    }

    /// <summary>Tamanho da malha de cascas em m (padrão do núcleo); os testes usam uma malha grossa para rodar rápido.</summary>
    public double MeshSize { get; set; } = 0.025;

    /// <summary>Passos de carga da análise plástica (padrão do núcleo).</summary>
    public int PlasticSteps { get; set; } = 10;

    /// <summary>Von Mises por peça na análise linear (<see cref="ConnectionFem.Analyze"/>) com a combinação escolhida da tabela.</summary>
    [RelayCommand(CanExecute = nameof(CanRunFem))]
    private Task FemStressAsync() => RunFem(FemRun.Stress);

    /// <summary>Deformação plástica por peça (<see cref="ConnectionFem.Plastic"/>, limite de 5%) com a combinação escolhida da tabela.</summary>
    [RelayCommand(CanExecute = nameof(CanRunFem))]
    private Task FemPlasticAsync() => RunFem(FemRun.Plastic);

    /// <summary>Flambagem linear (<see cref="ConnectionFem.Buckling"/>): fatores críticos dos três primeiros modos, sem limite.</summary>
    [RelayCommand(CanExecute = nameof(CanRunFem))]
    private Task FemBucklingAsync() => RunFem(FemRun.Buckling);

    private enum FemRun
    {
        Stress,
        Plastic,
        Buckling,
    }

    private async Task RunFem(FemRun run)
    {
        Error = "";
        FemResult = "";
        FemParts.Clear();
        if (Current is not { } c)
            return;
        var row = FemRow ?? EndForces.FirstOrDefault(r => r.Member == c.SupportedMember);
        if (row is null)
        {
            Error = _l["connections.error.noForces"];
            return;
        }

        StructuralModel model;
        GenericConnection generic;
        IReadOnlyList<MemberLoad> loads;
        try
        {
            model = ModelBridge.ToModel(_document);
            generic = Active(c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c));
            var ends = new List<MemberEndForces>();
            foreach (var r in EndForces.Where(r => r.Combination == row.Combination))
            {
                double[] v = [.. new[] { r.N, r.Vy, r.Vz, r.T, r.My, r.Mz }.Select(t =>
                    double.TryParse(t.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.IsFinite(x)
                        ? x : throw new FormatException(_l.Format("connections.error.forceRow", r.Combination)))];
                ends.Add(new MemberEndForces(r.Member, r.Combination, new Reacao.Codes.Design.SectionForces(0, v[0], v[1], v[2], v[3], v[4], v[5])));
            }

            loads = ConnectionFem.LoadsFrom(model, c, ends);
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            Error = e.Message;
            return;
        }

        // Na base de pilar a placa apoia no concreto: E_cs do f_ck da base (NBR 6118, 8.2.8); fora de C20–C90, o padrão do núcleo.
        var ec = c is ColumnBaseConnection b && b.Fck / 1000 is >= 20 and <= 90
            ? Reacao.Catalogs.Materials.Concrete.FromFck(b.Fck / 1000).SecantModulus : ConnectionFem.DefaultConcreteModulus;
        var document = _document;
        FemBusy = true;
        FemResult = _l["connections.fem.running"];
        var names = OperationLabels(c);
        string Piece(int part) => part < 0 ? _l.Format("connections.part.member", -part) : names.GetValueOrDefault(part, part.ToString(CultureInfo.InvariantCulture));
        string Mpa(double kPa) => (kPa / 1000).ToString("0", _l.Culture);
        try
        {
            if (run == FemRun.Buckling)
            {
                var bk = await Task.Run(() => ConnectionFem.Buckling(model, generic, loads, meshSize: MeshSize, concreteModulus: ec));
                if (FemIsStale(document, c))
                    return;
                FemResult = bk.Buckling.Modes.Count == 0 ? _l.Format("connections.fem.buckling.none", row.Combination)
                    : _l.Format("connections.fem.buckling", row.Combination, string.Join("; ", bk.Buckling.Modes.Select(m =>
                        _l.Format("connections.fem.buckling.mode", m.Number, m.Factor.ToString("0.00", _l.Culture)))));
                if (bk.Buckling.Modes.FirstOrDefault() is { } mode)
                {
                    // Modo 1: a forma do modo desloca a malha e pinta pelo deslocamento relativo ao maior.
                    var big = mode.Shape.Values.Select(Length).DefaultIfEmpty(0).Max();
                    double Node(int n) => big > 0 && mode.Shape.TryGetValue(n, out var d) ? Length(d) / big : 0;
                    ShowDeformed = true;
                    SetFem(bk.Linear.Mesh, s => s.Nodes.Average(n => Node(n.Id)), n => mode.Shape.GetValueOrDefault(n), _l["connections.fem.map.buckling"]);
                }
            }
            else if (run == FemRun.Plastic)
            {
                var (p, checks) = await Task.Run(() =>
                {
                    var p = ConnectionFem.Plastic(model, generic, loads, meshSize: MeshSize, steps: PlasticSteps, concreteModulus: ec);
                    return (p, ConnectionFem.Check(model, generic, p.Linear, p));
                });
                if (FemIsStale(document, c))
                    return;
                foreach (var x in p.Parts.OrderByDescending(x => x.PlasticStrain))
                    FemParts.Add(new FemPartRow(Piece(x.Part), Mpa(x.MaxVonMises), (x.PlasticStrain * 100).ToString("0.00", _l.Culture) + " %", x.Ok));
                FemResult = !p.Converged ? _l.Format("connections.fem.plastic.mechanism", row.Combination, p.Problem ?? "")
                    : _l.Format(p.Ok ? "connections.fem.plastic.ok" : "connections.fem.plastic.fail", row.Combination,
                        (p.Parts.Select(x => x.PlasticStrain).DefaultIfEmpty(0).Max() * 100).ToString("0.00", _l.Culture));
                // Verificação por peça (parafusos, soldas, chapas pelo limite de 5%) na aba Resultados; a malha pela casca no último passo.
                ShowChecks(c, checks);
                if (p.Step is { } step)
                    SetFem(p.Linear.Mesh, s => step.PlasticStrain.GetValueOrDefault(s.Id) / 0.05, n => step.Displacements.GetValueOrDefault(n),
                        _l["connections.fem.map.plastic"]);
            }
            else
            {
                var (r, checks) = await Task.Run(() =>
                {
                    var r = ConnectionFem.Analyze(model, generic, loads, meshSize: MeshSize, concreteModulus: ec);
                    return (r, ConnectionFem.Check(model, generic, r));
                });
                if (FemIsStale(document, c))
                    return;
                foreach (var x in r.Parts.OrderByDescending(x => x.Utilization))
                    FemParts.Add(new FemPartRow(Piece(x.Part), Mpa(x.MaxVonMises), x.Utilization.ToString("0.00", _l.Culture), x.Utilization <= 1));
                FemResult = _l.Format("connections.fem.stress", row.Combination,
                    r.Parts.Select(x => x.Utilization).DefaultIfEmpty(0).Max().ToString("0.00", _l.Culture));
                ShowChecks(c, checks);
                var fy = r.Parts.ToDictionary(x => x.Part, x => x.Fy);
                SetFem(r.Mesh, s => r.Result.ShellStress(s.Id).MaxVonMises / fy[r.ShellPart[s.Id]], n => r.Result.Displacement(n), _l["connections.fem.map.stress"]);
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            FemResult = "";
            Error = e.Message;
        }
        finally
        {
            FemBusy = false;
        }
    }

    /// <summary>Roda a edição; erro de validação da ligação vira mensagem.</summary>
    /// <summary>Modelo de cálculo por barra da genérica (formato 25): os esforços que entram e a distância da carga ao nó.</summary>
    public ObservableCollection<MemberModelRow> MemberModels { get; } = [];

    public bool HasMemberModels => MemberModels.Count > 0;

    private void LoadMemberModels(SteelConnection? c)
    {
        MemberModels.Clear();
        if (c is GenericConnection g)
        {
            foreach (var id in new[] { g.SupportedMember, g.SupportingMember }.Concat(g.OtherMembers ?? []).Where(id => id > 0).Distinct())
            {
                var model = g.MemberModels?.FirstOrDefault(x => x.Member == id);
                MemberModels.Add(new MemberModelRow(id, model?.Forces ?? ForceComponents.All, (model?.LoadDistance ?? 0).ToString("0.###", _l.Culture)));
            }
        }

        OnPropertyChanged(nameof(HasMemberModels));
    }

    /// <summary>Grava o modelo de cálculo das barras; barra com todos os esforços no nó fica sem entrada (o padrão).</summary>
    [RelayCommand]
    private void ApplyMemberModels()
    {
        if (Current is not GenericConnection g)
            return;
        var list = new List<ConnectionMemberModel>();
        foreach (var r in MemberModels)
        {
            if (!double.TryParse(r.Distance.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || !(d >= 0))
            {
                Error = _l.Format("connections.memberModel.error", r.Member);
                return;
            }

            if (r.Forces != ForceComponents.All || d > 0)
                list.Add(new ConnectionMemberModel(r.Member, r.Forces, d));
        }

        ReplaceCurrent(() => g with { MemberModels = list.Count > 0 ? list : null });
    }

    /// <summary>Refaz os grupos de ligações iguais (só os de duas ou mais), numerados pela primeira de cada um.</summary>
    private void Regroup(ModelDocument d)
    {
        _groups.Clear();
        var number = new Dictionary<string, int>();
        foreach (var g in d.Connections.OrderBy(c => c.Id).GroupBy(c => ConnectionEdits.Key(d, c)).Where(g => g.Count() > 1))
            foreach (var c in g)
                _groups[c.Id] = number.TryGetValue(g.Key, out var n) ? n : number[g.Key] = number.Count + 1;
    }

    /// <summary>
    /// Troca a ligação escolhida pela que <paramref name="make"/> monta e, com <see cref="ApplyToAlike"/>, faz o mesmo nas iguais a
    /// ela; diz em quantas a mudança entrou.
    /// </summary>
    private bool ReplaceCurrent(Func<SteelConnection> make)
    {
        if (Current is not { } before)
            return Execute(() => ConnectionEdits.Replace(make()));
        var alike = ApplyToAlike ? ConnectionEdits.Alike(_document, before) : [];
        if (!Execute(() => make() is var after && alike.Count == 0 ? ConnectionEdits.Replace(after) : ConnectionEdits.ReplaceAlike(before, after, alike)))
            return false;
        if (alike.Count > 0)
            Status = _l.Format("connections.alike.done", alike.Count);
        return true;
    }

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

/// <summary>Linha do modelo de cálculo de uma barra: os seis esforços e a distância da carga ao nó (m).</summary>
public sealed partial class MemberModelRow(int member, ForceComponents forces, string distance) : ObservableObject
{
    public int Member { get; } = member;

    [ObservableProperty] private bool _n = forces.HasFlag(ForceComponents.N);
    [ObservableProperty] private bool _vy = forces.HasFlag(ForceComponents.Vy);
    [ObservableProperty] private bool _vz = forces.HasFlag(ForceComponents.Vz);
    [ObservableProperty] private bool _mx = forces.HasFlag(ForceComponents.Mx);
    [ObservableProperty] private bool _my = forces.HasFlag(ForceComponents.My);
    [ObservableProperty] private bool _mz = forces.HasFlag(ForceComponents.Mz);
    [ObservableProperty] private string _distance = distance;

    public ForceComponents Forces =>
        (N ? ForceComponents.N : 0) | (Vy ? ForceComponents.Vy : 0) | (Vz ? ForceComponents.Vz : 0)
        | (Mx ? ForceComponents.Mx : 0) | (My ? ForceComponents.My : 0) | (Mz ? ForceComponents.Mz : 0);
}
