using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Codes.Timber;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

// Aba "Norma" da janela Tipo de barra: os campos do critério de aço, de concreto (NBR 6118) e de madeira (NBR 7190) que não são
// do MemberDesign (agressividade, cobrimento, classes de carregamento e umidade...), gravados só na barra
// (CriterionLink.Options) por cima do critério. Os campos que são do MemberDesign (K, flechas, só verificar) ficam nas
// outras abas.
public sealed partial class MemberDesignViewModel
{
    // Chaves que já são campos do MemberDesign (outras abas).
    private static readonly HashSet<string> DesignKeys = typeof(CriteriaKeys).GetFields()
        .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToHashSet(StringComparer.Ordinal);

    private readonly List<(CriteriaField Field, object Row)> _options = [];

    /// <summary>Linhas da aba (DesignText para números, DesignFlag para sim/não), na ordem da norma.</summary>
    public ObservableCollection<object> NormOptions { get; } = [];

    public bool HasNormOptions => NormOptions.Count > 0;

    /// <summary>As opções vão por cima do critério: só com todas as barras ligadas a um.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyOptionsCommand))]
    private bool _optionsLinked;

    [ObservableProperty]
    private string _normTitle = "";

    private void RefreshOptions()
    {
        _options.Clear();
        NormOptions.Clear();
        var kinds = _members.Select(m => m.Material.Kind).Distinct().ToList();
        var role = _initialRole ?? MemberRole.Beam;
        var (fields, title) = kinds switch
        {
            [MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete] => (ConcreteCriteriaFields.For(role), "ABNT NBR 6118:2023"),
            [MaterialKind.Steel] when _members.Select(m => SteelMemberDesigner.CodeOf(m.Section)).Distinct().ToList() is [{ } code] =>
                (CriteriaFields.For(code, role), code == SteelDesignCode.Nbr8800 ? "ABNT NBR 8800:2024" : "ABNT NBR 14762:2010"),
            [MaterialKind.Timber] => (TimberCriteriaFields.For(role), "ABNT NBR 7190-1:2022"),
            _ => ((IReadOnlyList<CriteriaField>)[], ""),
        };
        NormTitle = title;
        var effective = _members.Select(Options).ToList();
        var c = L.Culture;
        foreach (var f in fields.Where(f => !DesignKeys.Contains(f.Key)))
        {
            var values = effective.Select(o => o.GetValueOrDefault(f.Key)).Distinct().ToList();
            var label = f.Label.For(c.Name) + (f.Choices.Count > 0 ? $" ({string.Join(", ", f.Choices)})" : "") + (f.Default is { } d ? $" ({L["design.norm.default"]} {Shown(d, c)})" : "");
            object row = f.Kind == CriteriaFieldKind.Boolean
                ? new DesignFlag(label, values.Count == 1 ? bool.TryParse(values[0], out var b) ? b : f.Default as bool? ?? false : null)
                : new DesignText(label, f.Unit, values.Count == 1 && values[0] is { } v ? Shown(v, c) : "", values.Count > 1 ? L["properties.many.placeholder"] : "");
            _options.Add((f, row));
            NormOptions.Add(row);
        }

        OptionsLinked = _members.Count > 0 && _members.All(m => m.Criterion is not null);
        OnPropertyChanged(nameof(HasNormOptions));
    }

    private static string Shown(object v, CultureInfo c) => v switch
    {
        double d => d.ToString("0.###", c),
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d.ToString("0.###", c),
        _ => v.ToString() ?? "",
    };

    // Opções que valem para a barra: as do critério e, por cima, as dela (como StructuralModel.EffectiveDesignOptions).
    private IReadOnlyDictionary<string, string> Options(Member m)
    {
        var o = new Dictionary<string, string>(StringComparer.Ordinal);
        if (m.Criterion is not { } link)
            return o;
        foreach (var kv in CriterionEdits.Find(_document, link.Name)?.Options ?? new Dictionary<string, string>())
            o[kv.Key] = kv.Value;
        foreach (var kv in link.Options ?? new Dictionary<string, string>())
            o[kv.Key] = kv.Value;
        return o;
    }

    /// <summary>Grava nas barras as opções mudadas (vazio volta ao critério), num passo do desfazer.</summary>
    [RelayCommand(CanExecute = nameof(OptionsLinked))]
    private void ApplyOptions()
    {
        Message = "";
        var set = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (f, row) in _options)
        {
            switch (row)
            {
                case DesignText t when t.Dirty && f.Kind == CriteriaFieldKind.Choice:
                    var typed = t.Text.Trim().ToUpperInvariant();
                    if (typed.Length > 0 && !f.Choices.Contains(typed))
                    {
                        Error = L.Format("design.error.choice", t.Label);
                        return;
                    }

                    set[f.Key] = typed.Length == 0 ? null : typed;
                    break;
                case DesignText t when t.Dirty:
                    if (t.Value is double.NaN || t.Value <= f.ExclusiveMinimum)
                    {
                        Error = L.Format("design.error.number", t.Label);
                        return;
                    }

                    set[f.Key] = t.Value?.ToString("R", CultureInfo.InvariantCulture);
                    break;
                case DesignFlag g when g.Dirty:
                    set[f.Key] = g.Value == true ? "true" : "false";
                    break;
            }
        }

        Error = "";
        if (set.Count == 0)
        {
            Message = L["design.unchanged"];
            return;
        }

        var ids = _members.Select(m => m.Id).ToList();
        var edit = new EditCommand("edit.memberOptions", d =>
        {
            var members = d.Members;
            foreach (var id in ids)
            {
                var m = d.Members[id];
                if (m.Criterion is not { } link)
                    continue;
                var own = new Dictionary<string, string>(link.Options ?? new Dictionary<string, string>(), StringComparer.Ordinal);
                foreach (var (key, value) in set)
                {
                    if (value is null)
                        own.Remove(key);
                    else
                        own[key] = value;
                }

                members = members.SetItem(id, m.With(criterion: (link with { Options = own.Count == 0 ? null : own }, m.Design)));
            }

            return d with { Members = members };
        }, ids.Count);
        var done = _execute(edit);
        Message = done ? L.Format("design.applied", ids.Count) : L["design.unchanged"];
    }
}
