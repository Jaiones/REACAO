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

        var directions = new List<double>();
        foreach (var part in MemberWindDirections.Split(' ', ';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryNumber(part, out var a))
            {
                MemberWindResult = _l["windtools.members.directions"];
                return;
            }

            directions.Add(a);
        }

        if (directions.Count == 0)
        {
            MemberWindResult = _l["windtools.members.directions"];
            return;
        }

        var members = ModelBridge.ToModel(Document()).Members.Where(m => ids.Contains(m.Id)).ToList();
        var points = members.SelectMany(m => new[] { m.StartPoint, m.EndPoint }).ToList();
        var largest = new[] { points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y), points.Max(p => p.Z) - points.Min(p => p.Z) }.Max();
        var code = Code(w);
        var cls = w.BuildingClass is null ? code.ClassFor(largest) : Enum.Parse<BuildingClass>(w.BuildingClass);
        var q = MemberWindLoads.Pressure(code, w.V0, w.S1, Enum.Parse<TerrainCategory>(w.Category), cls, w.S3Group);
        var kind = MemberWindKind?.Value ?? 0;
        var c = _l.Culture;
        try
        {
            var made = directions.Select(a =>
            {
                var name = _l.Format("windtools.members.case", a.ToString("0.##", c));
                return kind switch
                {
                    1 => MemberWindLoads.Tower(name, members, code, TowerSection.Square, q, a),
                    2 => MemberWindLoads.Tower(name, members, code, TowerSection.Triangle, q, a),
                    3 => MemberWindLoads.IsolatedBars(name, members, code, q, a),
                    _ => MemberWindLoads.PlaneLattices(name, members, code, q, a),
                };
            }).ToList();
            Run(WindEdits.AddMemberCases(made.Select(m => m.Case).ToList()));
            MemberWindResult = string.Join(Environment.NewLine, made.SelectMany(m =>
                new[] { _l.Format("windtools.members.line", m.Case.Name, m.ShadowArea.ToString("0.00", c)) }.Concat(m.Warnings)));
        }
        catch (ArgumentException e)
        {
            MemberWindResult = e.Message;
        }
    }
}
