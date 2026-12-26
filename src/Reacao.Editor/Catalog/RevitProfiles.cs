using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Interop.Revit;

namespace Reacao.Editor.Catalog;

/// <summary>
/// Tipos do Revit que o catálogo não tem viram perfis do usuário no arquivo, com as cotas, para a verificação e as ligações
/// valerem para eles. Nos formados a frio do template as cotas vêm do nome do tipo ("U190x50x2.65"), porque a espessura e os
/// raios da família às vezes ficam repetidos de outra bitola; nos laminados americanos, das cotas e da área do Revit.
/// </summary>
public static partial class RevitProfiles
{
    /// <summary>Lê o pacote num modelo novo, com os perfis criados e as ligações.</summary>
    public static RevitImportResult Import(RevitPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var (created, notes) = Missing(package, []);
        using var scope = ProfileScope.For(new ModelDocument { ProfileDefinitions = [.. created] });
        var (model, warnings) = RevitExchange.Import(package, Compose);
        model.ProfileDefinitions = created;
        var (joints, jointNotes) = RevitJoints.Read(package, model);
        model.Connections = [.. joints];
        return new RevitImportResult(model, [.. notes, .. warnings, .. jointNotes]);
    }

    /// <summary>Perfis a criar para os tipos usados que não estão no catálogo, no arquivo nem no computador, com os avisos.</summary>
    /// <param name="inFile">Perfis que o arquivo já traz.</param>
    public static (IReadOnlyList<ProfileDefinition> Created, IReadOnlyList<string> Warnings) Missing(RevitPackage package, IReadOnlyList<ProfileDefinition> inFile)
    {
        var used = package.Bars.Select(b => b.Section).ToHashSet();
        var known = inFile.Select(p => p.Designation).Concat(UserProfileRegistry.Shared.Profiles.Select(p => p.Designation)).ToList();
        var (created, from, warnings) = (new List<ProfileDefinition>(), new List<string>(), new List<string>());
        foreach (var s in package.Sections.Where(s => used.Contains(s.Name)).DistinctBy(s => s.Name))
        {
            if (RevitTypeMap.Arrangement(s.Name) != CompositeArrangement.Single)
                warnings.Add($"Tipo {s.Name} do Revit lido como seção dupla com solda contínua e sem afastamento: confira na troca de perfil.");
            if (FilledTube(s) is not null)
                warnings.Insert(0, $"Tipo {s.Name} do Revit é tubo preenchido com concreto: entrou só o tubo de aço, sem a rigidez nem o peso do concreto, e as barras dele ficam não verificadas até você escolher a seção em Propriedades.");
            if (RevitExchange.ProfileOf(s.Name) is not null || known.Any(k => ProfileCatalog.Key(k) == ProfileCatalog.Key(RevitTypeMap.BaseName(s.Name)))
                || ProfileFor(s) is not { } profile || UserProfiles.Build(profile, known).Error is not null)
                continue;
            created.Add(UserProfiles.ToDefinition(profile));
            known.Add(profile.Designation);
            from.Add(profile.Designation);
        }

        if (from.Count > 0)
            warnings.Insert(0, $"Perfis fora do catálogo criados pelas cotas do Revit, só neste arquivo: {string.Join(", ", from)}.");
        return (created, warnings);
    }

    /// <summary>Seção dupla do template ("▢" caixão, "└ ┘" cantoneira dupla), com o nome do tipo para voltar ao Revit no mesmo; nulo no perfil simples.</summary>
    internal static Section? Compose(RevitSection s)
    {
        if (FilledTube(s) is { } tube)
            return tube;
        var arrangement = RevitTypeMap.Arrangement(s.Name);
        if (arrangement == CompositeArrangement.Single || RevitExchange.ProfileOf(s.Name) is not { } profile
            || CompositeSection.OptionsFor(profile.Shape).All(o => o.Arrangement != arrangement))
            return null;
        return CompositeReferences.ToSection(new CompositeSection(profile, arrangement, CompositeConnection.Welded)) with { Name = s.Name };
    }

    /// <summary>Pilar tubular do template ("CFT - Redondo - Coluna"): sem isto entraria como círculo cheio do diâmetro de fora. Sem perfil nem dimensões, a barra fica não verificada.</summary>
    private static Section? FilledTube(RevitSection s) =>
        s.Family.StartsWith("CFT", StringComparison.OrdinalIgnoreCase) && s.Parameters.TryGetValue("OD", out var d) && s.Parameters.TryGetValue("t", out var t)
            ? new CircularTubeSection(d, t).ToCoreSection() with { Name = s.Name, Bounds = null } : null;

    private static UserProfile? ProfileFor(RevitSection s)
    {
        var name = RevitTypeMap.BaseName(s.Name);
        if (ColdFormed().Match(name) is { Success: true } cold)
        {
            var n = cold.Groups["n"].Captures.Select(c => double.Parse(c.Value.Replace(',', '.'), CultureInfo.InvariantCulture)).ToList();
            (string Shape, string[] Names)? format = (cold.Groups["p"].Value.ToUpperInvariant(), n.Count) switch
            {
                ("U", 3) => ("U-dobrado", ["bw", "bf", "t"]),
                ("C" or "UE", 4) => ("UE-dobrado", ["bw", "bf", "D", "t"]),
                ("Z", 4) => ("ZE-dobrado", ["bw", "bf", "D", "t"]),
                _ => null,
            };
            if (format is not { } f)
                return null;
            var d = f.Names.Zip(n).ToDictionary(x => x.First, x => x.Second);
            d["ri"] = UserProfiles.Shape(f.Shape).Defaults(d)["ri"];
            return new UserProfile(name, f.Shape, d);
        }

        // Laminado americano: a área do Revit confere as cotas, e nada é criado sem ela.
        if (!(s.Area > 0))
            return null;
        if (Hollow().Match(name) is { Success: true } tube)
        {
            // Espessura de projeto dos tubos A500: 0,93 da nominal (ANSI/AISC 360-22, B4.2); nos A1085 vale a nominal.
            var (h, b, t) = (RevitTypeMap.Inch(tube.Groups["h"].Value), RevitTypeMap.Inch(tube.Groups["b"].Value), RevitTypeMap.Inch(tube.Groups["t"].Value));
            return new[] { 0.93 * t, t }.Select(x => SameArea(name, "tubo-retangular", s.Area, ("b", b), ("h", h), ("t", x), ("r", 2 * x)))
                .FirstOrDefault(p => p is not null);
        }

        if (!(s.Height > 0 && s.Width > 0 && s.FlangeThickness > 0 && s.WebThickness > 0))
            return null;
        var (depth, width, tf, tw) = (s.Height * 1000, s.Width * 1000, s.FlangeThickness * 1000, s.WebThickness * 1000);
        if (WideFlange().IsMatch(name))
        {
            // O raio da concordância é o que fecha a área: quatro cantos de (1 − π/4)·r².
            var corners = s.Area * 1e6 - 2 * width * tf - (depth - 2 * tf) * tw;
            return SameArea(name, "I", s.Area, ("d", depth), ("bf", width), ("tw", tw), ("tf", tf),
                ("r", corners > 0 && corners < 0.05 * s.Area * 1e6 ? Math.Sqrt(corners / (4 - Math.PI)) : 0));
        }

        return Channel().IsMatch(name) ? SameArea(name, "U-inclinado", s.Area, ("d", depth), ("bf", width), ("tw", tw), ("tf", tf)) : null;
    }

    /// <summary>O perfil, se a área pelas cotas fica a até 3% da do Revit; senão nulo.</summary>
    private static UserProfile? SameArea(string name, string shape, double area, params (string Name, double Value)[] dimensions)
    {
        var profile = new UserProfile(name, shape, dimensions.ToDictionary(d => d.Name, d => Math.Round(d.Value, 2)));
        return UserProfiles.Build(profile, []).Profile is { } p && Math.Abs(p.Properties.Area / area - 1) <= 0.03 ? profile : null;
    }

    [GeneratedRegex(@"^(?<p>U|UE|C|Z)\s*(?<n>\d+(?:[.,]\d+)?)(?:\s*[x×]\s*(?<n>\d+(?:[.,]\d+)?)){2,3}$", RegexOptions.IgnoreCase)]
    private static partial Regex ColdFormed();

    [GeneratedRegex(@"^HSS\s*(?<h>[\d./ -]+)[x×](?<b>[\d./ -]+)[x×](?<t>[\d./ -]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Hollow();

    [GeneratedRegex(@"^(W|HP|M)\s*\d+(\.\d+)?\s*[x×]\s*\d+(\.\d+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex WideFlange();

    [GeneratedRegex(@"^M?C\s*\d+(\.\d+)?\s*[x×]\s*\d+(\.\d+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Channel();
}
