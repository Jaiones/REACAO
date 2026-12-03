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

    static FormulaBlock() => FormulaProperty.Changed.AddClassHandler<FormulaBlock>((b, _) => b.Build());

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
        foreach (var (text, sub) in Parse(Formula ?? ""))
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
