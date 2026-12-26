using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

// Vento direto nas barras (Seção 8 da NBR 6123, MemberWindLoads da frente Vento): treliças paralelas, torre ou barras
// isoladas, um caso por direção, sobre as barras selecionadas e com o q do vento gravado no projeto.
public sealed partial class WindToolsViewModel
{
    /// <summary>Documento, barras selecionadas e execução da edição; postos pela tela do vento.</summary>
    public Func<ModelDocument>? Document { get; set; }

    public Func<IReadOnlyCollection<int>>? SelectedMembers { get; set; }

    public Action<EditCommand>? Run { get; set; }

    public IReadOnlyList<Choice<int>> MemberWindKinds => _memberWindKinds ??=
        new[] { "lattices", "square", "triangle", "isolated" }.Select((k, i) => new Choice<int>(_l["windtools.members." + k], i)).ToList();

    private IReadOnlyList<Choice<int>>? _memberWindKinds;

    [ObservableProperty]
    private Choice<int>? _memberWindKind;

    /// <summary>Direções em graus, separadas por espaço (0 = vento ao longo de +X).</summary>
    [ObservableProperty]
    private string _memberWindDirections = "0 90";

    [ObservableProperty]
    private string _memberWindResult = "";

    /// <summary>Acréscimo de largura só para o vento (cordão de luzes, cabos, revestimento), em mm; gravado nas barras.</summary>
    [ObservableProperty]
    private string _memberExtraWidth = "0";

    /// <summary>Grava o acréscimo de largura (Member.WindExtraWidth, formato 45) nas barras selecionadas, com desfazer.</summary>
    [RelayCommand]
    private void ApplyMemberExtraWidth()
    {
        var ids = SelectedMembers?.Invoke() ?? [];
        if (ids.Count == 0 || Run is null)
        {
            MemberWindResult = _l["windtools.members.none"];
            return;
        }

        if (!TryNumber(MemberExtraWidth, out var mm) || !(mm >= 0))
        {
            MemberWindResult = _l["windtools.members.extraInvalid"];
            return;
        }

        var m = mm / 1000;
        Run(new EditCommand("wind.extraWidth", d =>
        {
            var members = d.Members;
            foreach (var id in ids.Where(d.Members.ContainsKey))
                if (Math.Abs(d.Members[id].WindExtraWidth - m) > 1e-12)
                    members = members.SetItem(id, d.Members[id].With(windExtraWidth: m));
            return members == d.Members ? d : d with { Members = members };
        }, ids.Count));
        MemberWindResult = _l.Format("windtools.members.extraApplied", mm.ToString("0.##", _l.Culture), ids.Count);
    }

    [RelayCommand]
    private void GenerateMemberWind()
    {
        MemberWindResult = "";
        var w = wind();
        if (w is null || !(w.V0 > 0))
        {
            MemberWindResult = _l["windtools.error.noWind"];
            return;
        }

        var ids = SelectedMembers?.Invoke() ?? [];
        if (ids.Count == 0 || Document is null || Run is null)
        {
            MemberWindResult = _l["windtools.members.none"];
            return;
        }

        if (MemberDirections() is not { } directions)
            return;

        var members = ModelBridge.ToModel(Document()).Members.Where(m => ids.Contains(m.Id)).ToList();
        var points = members.SelectMany(m => new[] { m.StartPoint, m.EndPoint }).ToList();
        var largest = new[] { points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y), points.Max(p => p.Z) - points.Min(p => p.Z) }.Max();
        var code = Code(w);
        var cls = w.BuildingClass is null ? code.ClassFor(largest) : Enum.Parse<BuildingClass>(w.BuildingClass);
        var q = MemberWindLoads.Pressure(code, w.V0, w.S1, Enum.Parse<TerrainCategory>(w.Category), cls, w.S3Group);
        var kind = MemberWindKind?.Value ?? 0;
        var c = _l.Culture;
        var extra = members.Where(m => m.WindExtraWidth > 0).ToDictionary(m => m.Id, m => m.WindExtraWidth);
        try
        {
            var made = directions.Select(a =>
            {
                var name = _l.Format("windtools.members.case", a.ToString("0.##", c));
                return kind switch
                {
                    1 => MemberWindLoads.Tower(name, members, code, TowerSection.Square, q, a),
                    2 => MemberWindLoads.Tower(name, members, code, TowerSection.Triangle, q, a),
                    3 => MemberWindLoads.IsolatedBars(name, members, code, q, a, extraWidth: extra),
                    _ => MemberWindLoads.PlaneLattices(name, members, code, q, a),
                };
            }).ToList();
            Run(WindEdits.AddMemberCases(made.Select(m => m.Case).ToList()));
            var notes = extra.Count > 0 && kind != 3 ? [_l.Format("windtools.members.extraIgnored", extra.Count)] : Array.Empty<string>();
            MemberWindResult = string.Join(Environment.NewLine, made.SelectMany(m =>
                new[] { _l.Format("windtools.members.line", m.Case.Name, m.ShadowArea.ToString("0.00", c)) }.Concat(m.Warnings)).Concat(notes));
        }
        catch (ArgumentException e)
        {
            MemberWindResult = e.Message;
        }
    }

    /// <summary>Direções digitadas; nulo (com a mensagem posta) quando não há ou não são números.</summary>
    private List<double>? MemberDirections()
    {
        var directions = new List<double>();
        foreach (var part in MemberWindDirections.Split(' ', ';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryNumber(part, out var a))
            {
                MemberWindResult = _l["windtools.members.directions"];
                return null;
            }

            directions.Add(a);
        }

        if (directions.Count == 0)
            MemberWindResult = _l["windtools.members.directions"];
        return directions.Count == 0 ? null : directions;
    }

    /// <summary>
    /// Vento na montagem (ErectionWind): toda a estrutura sem fechamento, barra isolada da Tabela 26 com o S3 do Grupo 5;
    /// os casos verificam o contraventamento provisório e entram no grupo "Vento nas barras".
    /// </summary>
    [RelayCommand]
    private void GenerateErectionWind()
    {
        MemberWindResult = "";
        var w = wind();
        if (w is null || !(w.V0 > 0))
        {
            MemberWindResult = _l["windtools.error.noWind"];
            return;
        }

        if (Document is null || Run is null)
            return;
        var members = ModelBridge.ToModel(Document()).Members.ToList();
        if (members.Count == 0)
        {
            MemberWindResult = _l["windtools.members.empty"];
            return;
        }

        if (MemberDirections() is not { } directions)
            return;
        var points = members.SelectMany(m => new[] { m.StartPoint, m.EndPoint }).ToList();
        var largest = new[] { points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y), points.Max(p => p.Z) - points.Min(p => p.Z) }.Max();
        var code = Code(w);
        var cls = w.BuildingClass is null ? code.ClassFor(largest) : Enum.Parse<BuildingClass>(w.BuildingClass);
        var c = _l.Culture;
        var made = ErectionWind.Cases(members, code, w.V0, w.S1, Enum.Parse<TerrainCategory>(w.Category), cls, directions);
        Run(WindEdits.AddMemberCases(made.Select(m => m.Case).ToList()));
        MemberWindResult = string.Join(Environment.NewLine, new[] { _l.Format("windtools.members.erectionDone", code.S3(ErectionWind.S3Group).Value.ToString("0.00", c)) }
            .Concat(made.SelectMany(m => new[] { _l.Format("windtools.members.line", m.Case.Name, m.ShadowArea.ToString("0.00", c)) }.Concat(m.Warnings))));
    }
}
