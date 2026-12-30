using Reacao.Core.Model;

namespace Reacao.Codes.Imperfections;

/// <summary>Resultado da geração de um caso de imperfeição global.</summary>
/// <param name="Case">Caso criado e já acrescentado ao modelo.</param>
/// <param name="Notes">Cargas do caso de origem que não puderam ser convertidas, em frases prontas para a tela.</param>
public sealed record NotionalLoadResult(LoadCase Case, IReadOnlyList<string> Notes);

/// <summary>
/// Imperfeições globais como casos de carga (ADR 0044): forças horizontais equivalentes a um desaprumo, iguais às
/// cargas verticais de um caso multiplicadas pela inclinação, com a mesma distribuição das cargas verticais.
/// <para>
/// Carga vertical para baixo gera força horizontal no sentido positivo da direção escolhida; o sentido contrário
/// vem do sinal na combinação. A geração é linear: a imperfeição de uma combinação é a soma das imperfeições dos
/// casos com os mesmos coeficientes — por isso há um caso de imperfeição por caso de cargas e por direção, ligado
/// ao de origem por <see cref="LoadCase.Imperfection"/>.
/// </para>
/// <para>
/// O valor da inclinação é dado de entrada: quem o define é a norma de dimensionamento (aço, concreto), que ainda
/// não faz parte do Reação. Momentos, temperatura, recalques e variações de comprimento não têm parcela vertical e
/// não geram força.
/// </para>
/// </summary>
public static class NotionalLoads
{
    /// <summary>
    /// Cria no modelo o caso de imperfeição global de <paramref name="source"/> na direção dada.
    /// </summary>
    /// <param name="model">Modelo que contém o caso de origem.</param>
    /// <param name="source">Caso de cargas verticais.</param>
    /// <param name="angle">Inclinação (rad): razão entre a força horizontal e a carga vertical. Positiva.</param>
    /// <param name="direction"><see cref="LoadDirection.GlobalX"/> ou <see cref="LoadDirection.GlobalY"/>.</param>
    /// <param name="name">Nome do caso; nulo = "Imperfeição X (nome do caso de origem)".</param>
    public static NotionalLoadResult Create(StructuralModel model, LoadCase source, double angle, LoadDirection direction, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(source);
        if (!model.LoadCases.Any(c => ReferenceEquals(c, source)))
        {
            throw new ArgumentException($"O caso \"{source.Name}\" não pertence a este modelo.", nameof(source));
        }

        if (source.Imperfection is not null)
        {
            throw new ArgumentException($"O caso \"{source.Name}\" já é um caso de imperfeição.", nameof(source));
        }

        if (direction is not (LoadDirection.GlobalX or LoadDirection.GlobalY))
        {
            throw new ArgumentException("A imperfeição global precisa ter direção global X ou Y.", nameof(direction));
        }

        if (direction == LoadDirection.GlobalY && model.Space == ModelSpace.PlaneXZ)
        {
            throw new ArgumentException("No modelo plano XZ, a imperfeição global só pode ter direção X.", nameof(direction));
        }

        if (!(angle > 0) || !double.IsFinite(angle))
        {
            throw new ArgumentOutOfRangeException(nameof(angle), "A inclinação precisa ser positiva.");
        }

        var letter = direction == LoadDirection.GlobalX ? "X" : "Y";
        var target = new LoadCase(name ?? $"Imperfeição {letter} ({source.Name})")
        {
            Nature = source.Nature,
            Occurrence = source.Occurrence,
            Imperfection = new ImperfectionLink(source, direction, angle),
        };
        var notes = Fill(model, target);
        model.AddLoadCase(target);
        return new NotionalLoadResult(target, notes);
    }

    /// <summary>
    /// Acrescenta a <paramref name="target"/> as forças horizontais do vínculo <see cref="LoadCase.Imperfection"/> dele, calculadas
    /// com as cargas e os perfis atuais do caso de origem no <paramref name="model"/>. Serve para refazer na hora do cálculo um
    /// caso de imperfeição cujas cargas gravadas ficaram velhas (troca de perfis, carga editada): esvazie-o antes.
    /// </summary>
    /// <returns>Cargas do caso de origem que não puderam ser convertidas, em frases prontas para a tela.</returns>
    public static IReadOnlyList<string> Fill(StructuralModel model, LoadCase target)
    {
        ArgumentNullException.ThrowIfNull(model);
        var link = target?.Imperfection ?? throw new ArgumentException("O caso não é de imperfeição.", nameof(target));
        var (source, angle, direction) = (link.Source, link.Angle, link.Direction);
        var axis = direction == LoadDirection.GlobalX ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0);
        var shellDirection = direction == LoadDirection.GlobalX ? ShellLoadDirection.GlobalX : ShellLoadDirection.GlobalY;
        var notes = new List<string>();

        // Componente vertical (Z global) de uma carga unitária na direção dada, e o fator de carga projetada.
        static double Vertical(Member m, LoadDirection d, bool projected)
        {
            var axes = m.LocalAxes();
            return d switch
            {
                LoadDirection.GlobalZ => projected ? HorizontalRatio(m) : 1.0,
                LoadDirection.LocalX => axes[0, 2],
                LoadDirection.LocalY => axes[1, 2],
                LoadDirection.LocalZ => axes[2, 2],
                _ => 0.0,
            };
        }

        foreach (var l in source.NodalLoads.Where(l => l.Fz != 0))
        {
            var h = -angle * l.Fz;
            target.Add(new NodalLoad(l.Node, direction == LoadDirection.GlobalX ? h : 0, direction == LoadDirection.GlobalY ? h : 0));
        }

        foreach (var l in source.UniformLoads)
        {
            var k = Vertical(l.Member, l.Direction, l.Projected);
            if (k != 0 && l.Value != 0)
            {
                target.Add(new MemberUniformLoad(l.Member, direction, -angle * k * l.Value));
            }
        }

        foreach (var l in source.DistributedLoads)
        {
            var k = Vertical(l.Member, l.Direction, l.Projected);
            if (k != 0 && (l.StartValue != 0 || l.EndValue != 0))
            {
                target.Add(new MemberDistributedLoad(
                    l.Member, direction, -angle * k * l.StartValue, -angle * k * l.EndValue, l.StartPosition, l.EndPosition));
            }
        }

        foreach (var l in source.PointLoads)
        {
            var k = Vertical(l.Member, l.Direction, false);
            if (k != 0 && l.Value != 0)
            {
                target.Add(new MemberPointLoad(l.Member, direction, -angle * k * l.Value, l.Position));
            }
        }

        foreach (var l in source.ShellPressures)
        {
            double k;
            if (l.Direction == ShellLoadDirection.GlobalZ)
            {
                k = 1.0;
            }
            else if (l.Direction == ShellLoadDirection.LocalZ)
            {
                k = Normal(l.Shell).Z;
            }
            else
            {
                continue;
            }

            if (k != 0)
            {
                target.Add(new ShellPressure(l.Shell, -angle * k * l.Value, shellDirection)
                {
                    NodeValues = l.NodeValues?.Select(v => -angle * k * v).ToArray(),
                });
            }
        }

        foreach (var l in source.ShellPointLoads.Where(l => l.Force.Z != 0))
        {
            target.Add(new ShellPointLoad(l.Shell, l.Point, axis * (-angle * l.Force.Z)));
        }

        foreach (var l in source.ShellEdgeLoads.Where(l => l.Force.Z != 0 || (l.ForceAtEnd?.Z ?? 0) != 0))
        {
            target.Add(new ShellEdgeLoad(l.Shell, l.Edge, axis * (-angle * l.Force.Z))
            {
                ForceAtEnd = l.ForceAtEnd is { } end ? axis * (-angle * end.Z) : null,
            });
        }

        foreach (var l in source.SolidFaceLoads.Where(l => l.Traction.Z != 0))
        {
            target.Add(new SolidFaceLoad(l.Solid, l.Face, axis * (-angle * l.Traction.Z)));
        }

        if (source.SolidPressures.Count > 0)
        {
            notes.Add($"Caso \"{source.Name}\": a pressão em face de sólido não foi convertida em força horizontal.");
        }

        if (source.IncludeSelfWeight)
        {
            // Peso próprio: γ·A por comprimento nas barras e γ·t por área nas cascas, como no motor de cálculo.
            foreach (var m in model.Members.OrderBy(m => m.Id))
            {
                var start = angle * source.SelfWeightFactor * m.Material.UnitWeight * m.Section.Area;
                var end = angle * source.SelfWeightFactor * m.Material.UnitWeight * (m.SectionAtEnd ?? m.Section).Area;
                if (start == 0 && end == 0)
                {
                    continue;
                }

                if (start == end)
                {
                    target.Add(new MemberUniformLoad(m, direction, start));
                }
                else
                {
                    target.Add(new MemberDistributedLoad(m, direction, start, end));
                }
            }

            foreach (var s in model.Shells.OrderBy(s => s.Id).Where(s => s.Material.UnitWeight > 0))
            {
                target.Add(new ShellPressure(s, angle * source.SelfWeightFactor * s.Material.UnitWeight * s.Thickness, shellDirection));
            }

            if (model.Solids.Any(s => s.Material.UnitWeight > 0))
            {
                notes.Add($"Caso \"{source.Name}\": o peso próprio dos sólidos não foi convertido em força horizontal.");
            }
        }

        return notes;
    }

    /// <summary>
    /// Cria os casos de imperfeição de todos os casos permanentes e variáveis de uso do modelo (os que carregam peso),
    /// em X e, no modelo espacial, em Y. Casos de vento, temperatura, excepcionais e sem natureza ficam de fora.
    /// </summary>
    public static IReadOnlyList<NotionalLoadResult> CreateForGravityCases(StructuralModel model, double angle)
    {
        ArgumentNullException.ThrowIfNull(model);
        var directions = model.Space == ModelSpace.PlaneXZ
            ? new[] { LoadDirection.GlobalX }
            : new[] { LoadDirection.GlobalX, LoadDirection.GlobalY };
        var sources = model.LoadCases
            .Where(c => c.Imperfection is null && c.Nature is LoadNature.Permanent or LoadNature.Variable && !model.IsPartialArrangement(c))
            .ToList();
        var results = new List<NotionalLoadResult>();
        foreach (var source in sources)
        {
            foreach (var direction in directions)
            {
                var already = model.LoadCases.Any(c =>
                    c.Imperfection is { } link && ReferenceEquals(link.Source, source) && link.Direction == direction);
                if (already)
                {
                    continue;
                }

                var result = Create(model, source, angle, direction);
                results.Add(result);
            }
        }

        return results;
    }

    private static double HorizontalRatio(Member m)
    {
        var a = m.StartPoint;
        var b = m.EndPoint;
        return Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)) / m.Length;
    }

    private static Vector3 Normal(ShellElement shell)
    {
        Vector3 P(int i) => new(shell.Nodes[i].X, shell.Nodes[i].Y, shell.Nodes[i].Z);
        var last = shell.Nodes.Count == 4 ? 3 : 2;
        var n = shell.Nodes.Count == 4 ? Vector3.Cross(P(2) - P(0), P(3) - P(1)) : Vector3.Cross(P(1) - P(0), P(last) - P(0));
        return n * (1.0 / n.Length);
    }
}
