using System.Net;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>Localizador, consulta ao PyPI, termos de uso e instalação, sem rede e sem OpenSees.</summary>
public class LocatorTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        public List<string> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.ToString());
            return Task.FromResult(_respond(request));
        }
    }

    private static readonly OpenSeesInstallation Installed = new("python3", Array.Empty<string>(), "3.12.3", "3.8.0.0", "3.8.0");

    [Theory]
    [InlineData("3.8.0.0", "3.8.0.0", 0)]
    [InlineData("3.8.0.1", "3.8.0.0", 1)]
    [InlineData("3.10.0", "3.9.5.2", 1)]
    [InlineData("3.7.1.2", "3.8", -1)]
    [InlineData("3.8", "3.8.0.0", 0)]
    [InlineData("3.8.0rc1", "3.8.0", 0)]
    public void Compara_versoes_pelos_numeros(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(OpenSeesLocator.CompareVersions(a, b)));

    [Fact]
    public async Task Avisa_quando_ha_versao_nova_no_PyPI()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"info\": {\"version\": \"3.9.1.0\"}}") });
        using var http = new HttpClient(handler);
        var check = await OpenSeesLocator.CheckForUpdateAsync(Installed, http, Token);
        Assert.Equal(new[] { "https://pypi.org/pypi/openseespy/json" }, handler.Requests);
        Assert.Equal("3.8.0.0", check.Installed);
        Assert.Equal("3.9.1.0", check.Latest);
        Assert.True(check.NewerAvailable);
        var d = Assert.Single(check.Diagnostics);
        Assert.Equal(BridgeDiagnostics.NewerVersion, d.Code);
        Assert.Equal("3.9.1.0", d["nova"]);
        Assert.Equal("3.8.0.0", d["instalada"]);
    }

    [Fact]
    public async Task Sem_versao_nova_e_sem_rede()
    {
        using var same = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"info\": {\"version\": \"3.8.0.0\"}}") }));
        var check = await OpenSeesLocator.CheckForUpdateAsync(Installed, same, Token);
        Assert.False(check.NewerAvailable);
        Assert.Empty(check.Diagnostics);

        using var offline = new HttpClient(new FakeHandler(_ => throw new HttpRequestException("sem rede")));
        var failed = await OpenSeesLocator.CheckForUpdateAsync(Installed, offline, Token);
        Assert.Null(failed.Latest);
        Assert.False(failed.NewerAvailable);
        Assert.Equal(BridgeDiagnostics.PyPiUnavailable, Assert.Single(failed.Diagnostics).Code);

        using var notInstalled = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"info\": {\"version\": \"3.9.0\"}}") }));
        var none = await OpenSeesLocator.CheckForUpdateAsync(null, notInstalled, Token);
        Assert.Equal("3.9.0", none.Latest);
        Assert.False(none.NewerAvailable);
    }

    [Fact]
    public void Caminho_indicado_pelo_usuario_nao_e_trocado_por_outro()
    {
        Assert.Equal(new[] { "C:\\Python312\\python.exe" }, OpenSeesLocator.Candidates("C:\\Python312\\python.exe").Select(c => c.Command));
        var automatic = OpenSeesLocator.Candidates(null).Select(c => c.Command).ToArray();
        Assert.Contains("python3", automatic);
        Assert.Contains("python", automatic);
    }

    [Fact]
    public void Instalacao_descreve_o_que_falta()
    {
        var noPackage = new OpenSeesInstallation("python3", Array.Empty<string>(), "3.12.3", null, null);
        Assert.False(noPackage.IsUsable);
        Assert.Equal(BridgeDiagnostics.NotInstalled, noPackage.MissingDiagnostic().Code);
        Assert.Equal("não instalado", noPackage.Engine.Version);

        var broken = new OpenSeesInstallation("python3", Array.Empty<string>(), "3.12.3", "3.8.0.0", null, "ImportError: libgfortran");
        Assert.False(broken.IsUsable);
        var d = broken.MissingDiagnostic();
        Assert.Equal(BridgeDiagnostics.ImportFailed, d.Code);
        Assert.Contains("libgfortran", d.Message);

        var executable = new OpenSeesInstallation("C:\\OpenSees\\OpenSees.exe", Array.Empty<string>(), null, null, "3.7.1") { IsExecutable = true };
        Assert.True(executable.IsUsable);
        Assert.Equal(ScriptLanguage.Tcl, executable.Language);
        Assert.Equal(ScriptLanguage.Python, Installed.Language);
        Assert.Contains("executável Tcl", executable.Engine.Detail);
        var silent = executable with { OpenSeesVersion = null };
        Assert.False(silent.IsUsable);
        Assert.Equal(BridgeDiagnostics.ExecutableNotFound, silent.MissingDiagnostic().Code);
        Assert.True(Installed.IsUsable);
    }

    [Fact]
    public async Task Executavel_inexistente()
    {
        var missing = await OpenSeesLocator.LocateExecutableAsync(Path.Combine(Path.GetTempPath(), "nao-existe", "OpenSees"), Token);
        Assert.Null(missing.Installation);
        Assert.Equal(BridgeDiagnostics.ExecutableNotFound, Assert.Single(missing.Diagnostics).Code);

        var executable = new OpenSeesInstallation("opensees-que-nao-existe-no-reacao", Array.Empty<string>(), null, null, "3.7.1") { IsExecutable = true };
        var run = await OpenSeesRunner.RunAsync(executable, "puts oi\n", cancellationToken: Token);
        Assert.Equal(BridgeDiagnostics.ExecutableNotFound, Assert.Single(run.Diagnostics).Code);
    }

    [Fact]
    public async Task Sem_aceite_dos_termos_nada_e_instalado()
    {
        var python = new OpenSeesInstallation("python-que-nao-existe-no-reacao", Array.Empty<string>(), "3.12.3", null, null);
        var refused = await OpenSeesInstaller.InstallOrUpdateAsync(python, acceptance: null, cancellationToken: Token);
        Assert.False(refused.Succeeded);
        Assert.Null(refused.Process);
        Assert.Equal(BridgeDiagnostics.TermsNotAccepted, Assert.Single(refused.Diagnostics).Code);

        // Com o aceite, o instalador tenta rodar o pip (aqui num Python que não existe: falha sem instalar nada).
        var acceptance = OpenSeesLicense.Accept(OpenSeesLicense.Terms, DateTimeOffset.UnixEpoch);
        Assert.Same(OpenSeesLicense.Terms, acceptance.Terms);
        var attempted = await OpenSeesInstaller.InstallOrUpdateAsync(python, acceptance, cancellationToken: Token);
        Assert.False(attempted.Succeeded);
        Assert.NotNull(attempted.Process);
        Assert.Equal(BridgeDiagnostics.PythonNotFound, Assert.Single(attempted.Diagnostics).Code);
        Assert.Equal(new[] { "-m", "pip", "install", "--upgrade", "openseespy" }, OpenSeesInstaller.PipArguments);
    }

    [Fact]
    public async Task Termos_trazem_o_endereco_oficial_o_resumo_e_o_texto_baixado_na_hora()
    {
        var terms = OpenSeesLicense.Terms;
        Assert.Equal("https://opensees.berkeley.edu/OpenSees/copyright.php", terms.Url);
        Assert.Contains("Universidade da Califórnia", terms.SummaryPtBr);
        Assert.Contains("não comerciais", terms.SummaryPtBr);
        Assert.Contains("University of California", terms.SummaryEnUs);
        Assert.Null(terms.FullText);

        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html><head><style>p { color: red; }</style></head><body><h1>Copyright</h1><p>Texto&nbsp;de <b>teste</b>.</p><script>x()</script></body></html>"),
        });
        using var http = new HttpClient(handler);
        var fetched = await OpenSeesLicense.FetchAsync(http, Token);
        Assert.Equal(new[] { terms.Url }, handler.Requests);
        Assert.Equal("Copyright Texto de teste .", fetched.FullText);

        using var offline = new HttpClient(new FakeHandler(_ => throw new HttpRequestException("sem rede")));
        Assert.Same(terms, await OpenSeesLicense.FetchAsync(offline, Token));
    }
}
