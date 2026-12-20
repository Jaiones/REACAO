using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Reacao.App.Views.Controls;

/// <summary>
/// Fórmula em texto com índices: <c>F_{d}</c> escreve o "d" menor e abaixo da linha. Basta para as equações das
/// combinações; não é um editor de equações.
/// </summary>
public sealed class FormulaBlock : TextBlock
{
    public static readonly StyledProperty<string?> FormulaProperty =
        AvaloniaProperty.Register<FormulaBlock, string?>(nameof(Formula));

    /// <summary>
    /// Também lê o índice sem chaves das trilhas das normas: <c>M_x,Sd</c> vira M com "x,Sd" abaixo (letras, números e
    /// vírgulas entre eles).
    /// </summary>
    public static readonly StyledProperty<bool> PlainSubscriptsProperty =
        AvaloniaProperty.Register<FormulaBlock, bool>(nameof(PlainSubscripts));

    static FormulaBlock()
    {
        FormulaProperty.Changed.AddClassHandler<FormulaBlock>((b, _) => b.Build());
        PlainSubscriptsProperty.Changed.AddClassHandler<FormulaBlock>((b, _) => b.Build());
    }

    public bool PlainSubscripts
    {
        get => GetValue(PlainSubscriptsProperty);
        set => SetValue(PlainSubscriptsProperty, value);
    }

    /// <summary>Troca <c>X_abc</c> e <c>X_a,bc</c> por <c>X_{abc}</c> e <c>X_{a,bc}</c>; o que já tem chaves fica.</summary>
    public static string Braced(string formula) =>
        System.Text.RegularExpressions.Regex.Replace(formula, @"_(?!\{)([\p{L}0-9]+(?:,[\p{L}0-9]+)*)", "_{$1}");

    public string? Formula
    {
        get => GetValue(FormulaProperty);
        set => SetValue(FormulaProperty, value);
    }

    /// <summary>Partes da fórmula: texto normal e índices.</summary>
    public static IReadOnlyList<(string Text, bool Subscript)> Parse(string formula)
    {
        var parts = new List<(string, bool)>();
        var i = 0;
        var normal = new System.Text.StringBuilder();
        while (i < formula.Length)
        {
            if (formula[i] == '_' && i + 1 < formula.Length && formula[i + 1] == '{')
            {
                var end = formula.IndexOf('}', i + 2);
                if (end > 0)
                {
                    if (normal.Length > 0)
                    {
                        parts.Add((normal.ToString(), false));
                        normal.Clear();
                    }

                    parts.Add((formula[(i + 2)..end], true));
                    i = end + 1;
                    continue;
                }
            }

            normal.Append(formula[i]);
            i++;
        }

        if (normal.Length > 0)
            parts.Add((normal.ToString(), false));
        return parts;
    }

    private void Build()
    {
        Inlines ??= [];
        Inlines.Clear();
        var formula = Formula ?? "";
        foreach (var (text, sub) in Parse(PlainSubscripts ? Braced(formula) : formula))
        {
            var run = new Run(text);
            if (sub)
            {
                run.FontSize = FontSize * 0.68;
                run.BaselineAlignment = BaselineAlignment.Subscript;
            }

            Inlines.Add(run);
        }
    }
}
