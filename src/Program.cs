using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GetCli;

internal sealed record SearchResult(string Title, string Url, string Source);

internal static class Program
{
    private const string Version = "2.0.0";
    private static readonly HttpClient Http = CreateClient();
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GET");
    private static readonly string Downloads = Path.Combine(Root, "Downloads");
    private static readonly string ResultsFile = Path.Combine(Root, "last-search.json");

    private static HttpClient CreateClient()
    {
        var client = new HttpClient();
        client.Timeout = TimeSpan.FromSeconds(18);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GET-Git-Easy-Tool/2.0.0");
        return client;
    }

    public static async Task<int> Main(string[] args)
    {
        Directory.CreateDirectory(Downloads);
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
        {
            Help();
            return 0;
        }

        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "version":
                    Console.WriteLine($"GET {Version}");
                    return 0;
                case "search":
                    if (args.Length < 2) throw new ArgumentException("Uso: get search <nombre> [--site dominio]");
                    await SearchAsync(args[1..]);
                    return 0;
                case "info":
                    if (args.Length != 2 || !int.TryParse(args[1], out int index))
                        throw new ArgumentException("Uso: get info <numero>");
                    ShowInfo(index);
                    return 0;
                case "download":
                    if (args.Length != 2) throw new ArgumentException("Uso: get download <URL-HTTPS-al-EXE>");
                    await DownloadAsync(args[1], install: false);
                    return 0;
                case "install":
                    if (args.Length != 2) throw new ArgumentException("Uso: get install <URL-HTTPS-al-EXE>");
                    await DownloadAsync(args[1], install: true);
                    return 0;
                case "list":
                    Console.WriteLine("La lista de aplicaciones gestionadas se incorporará en una versión futura.");
                    return 0;
                case "uninstall":
                    Console.WriteLine("La desinstalación se incorporará en una versión futura.");
                    return 0;
                default:
                    throw new ArgumentException($"Comando desconocido: {args[0]}. Ejecuta 'get help'.");
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"GET: {ex.Message}");
            return 1;
        }
    }

    private static void Help()
    {
        Console.WriteLine($"""
        GET - Git Easy Tool {Version}
        Gestor experimental de aplicaciones para Windows.

        Comandos:
          get help
          get version
          get search <nombre> [--site dominio]
          get info <numero>
          get download <URL-HTTPS-al-EXE>
          get install <URL-HTTPS-al-EXE>
          get list
          get uninstall <nombre>

        Ejemplos:
          get search firefox
          get search editor --site code.visualstudio.com
          get info 1
          get install https://dominio-oficial.example/app-setup.exe

        Búsqueda web: DuckDuckGo HTML + Brave Search Web.
        Búsqueda directa: get search <nombre> --site <dominio>.
        No hay catálogo propio ni dependencia obligatoria de GitHub/GitLab.
        """);
    }

    private static async Task SearchAsync(string[] args)
    {
        string? site = null;
        var queryParts = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--site" && i + 1 < args.Length) site = args[++i];
            else queryParts.Add(args[i]);
        }
        string query = string.Join(' ', queryParts).Trim();
        if (query.Length == 0) throw new ArgumentException("Indica el nombre de una aplicación.");

        Console.WriteLine($"Buscando '{query}' en Internet...");
        var results = new List<SearchResult>();
        results.AddRange(await SearchDuckDuckGo(query + " official website download"));
        if (results.Count < 3)
            results.AddRange(await SearchBrave(query + " official website download"));
        if (!string.IsNullOrWhiteSpace(site))
            results.AddRange(await SearchDirectSite(site, query));

        results = results
            .Where(r => Uri.TryCreate(r.Url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
            .GroupBy(r => NormalizeUrl(r.Url), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(15).ToList();

        if (results.Count == 0)
        {
            Console.WriteLine("No se obtuvieron resultados. El buscador puede haber cambiado o limitado solicitudes.");
            return;
        }

        var state = new SearchState(query, DateTimeOffset.UtcNow, results);
        await File.WriteAllTextAsync(ResultsFile, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        for (int i = 0; i < results.Count; i++)
        {
            Console.WriteLine($"[{i + 1}] {results[i].Title}");
            Console.WriteLine($"    {results[i].Url}");
            Console.WriteLine($"    Fuente: {results[i].Source}");
        }
        Console.WriteLine("\nLos resultados no certifican que un sitio sea oficial. Revisa el dominio.");
    }

    private static async Task<List<SearchResult>> SearchDuckDuckGo(string query)
    {
        var output = new List<SearchResult>();
        try
        {
            string url = "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query);
            string html = await Http.GetStringAsync(url);
            foreach (Match m in Regex.Matches(html,
                """(?is)<a[^>]*class="[^"]*result__a[^"]*"[^>]*href="([^"]+)"[^>]*>(.*?)</a>"""))
            {
                string link = WebUtility.HtmlDecode(m.Groups[1].Value);
                string title = CleanHtml(m.Groups[2].Value);
                if (Uri.TryCreate(link, UriKind.Absolute, out var parsed) &&
                    parsed.Host.Contains("duckduckgo.com", StringComparison.OrdinalIgnoreCase) &&
                    parsed.Query.Contains("uddg=", StringComparison.Ordinal))
                {
                    var encoded = System.Web.HttpUtility.ParseQueryString(parsed.Query).Get("uddg");
                    if (!string.IsNullOrWhiteSpace(encoded)) link = encoded;
                }
                if (Uri.TryCreate(link, UriKind.Absolute, out var target) && target.Scheme == "https")
                    output.Add(new SearchResult(title, target.ToString(), "DuckDuckGo HTML"));
            }
        }
        catch (Exception ex) { Console.WriteLine($"DuckDuckGo no disponible: {ex.Message}"); }
        return output;
    }

    private static async Task<List<SearchResult>> SearchBrave(string query)
    {
        var output = new List<SearchResult>();
        try
        {
            string url = "https://search.brave.com/search?q=" + Uri.EscapeDataString(query) + "&source=web";
            string html = await Http.GetStringAsync(url);
            foreach (Match m in Regex.Matches(html,
                """(?is)<a[^>]+href="(https://[^"]+)"[^>]*>(.*?)</a>"""))
            {
                string link = WebUtility.HtmlDecode(m.Groups[1].Value);
                string title = CleanHtml(m.Groups[2].Value);
                if (title.Length > 2 && !link.Contains("brave.com", StringComparison.OrdinalIgnoreCase))
                    output.Add(new SearchResult(title, link, "Brave Search Web"));
            }
        }
        catch (Exception ex) { Console.WriteLine($"Brave Search no disponible: {ex.Message}"); }
        return output;
    }

    private static async Task<List<SearchResult>> SearchDirectSite(string domain, string query)
    {
        var output = new List<SearchResult>();
        domain = domain.Trim().Trim('/');
        if (domain.Contains("://")) domain = new Uri(domain).Host;
        if (domain.Contains('/') || domain.Contains('@') || domain.Contains(' ')) return output;
        string baseUrl = "https://" + domain + "/";
        try
        {
            string html = await Http.GetStringAsync(baseUrl);
            string title = CleanHtml(Regex.Match(html, """(?is)<title[^>]*>(.*?)</title>""").Groups[1].Value);
            output.Add(new SearchResult(
                string.IsNullOrWhiteSpace(title) ? $"{domain} (sitio indicado)" : title,
                baseUrl, "Sitio directo"));
            foreach (Match m in Regex.Matches(html, """(?is)href=["']([^"'#]+)["']"""))
            {
                string href = WebUtility.HtmlDecode(m.Groups[1].Value);
                if (Regex.IsMatch(href, @"(?i)(download|downloads|installer|setup)"))
                {
                    if (Uri.TryCreate(new Uri(baseUrl), href, out var target) && target.Scheme == "https")
                        output.Add(new SearchResult("Enlace relacionado con descargas", target.ToString(), "Sitio directo"));
                }
            }
        }
        catch (Exception ex) { Console.WriteLine($"No se pudo consultar {domain}: {ex.Message}"); }
        return output;
    }

    private static string CleanHtml(string html)
    {
        string text = Regex.Replace(html, "<.*?>", " ");
        return WebUtility.HtmlDecode(Regex.Replace(text, @"\s+", " ")).Trim();
    }

    private static string NormalizeUrl(string value)
    {
        var u = new Uri(value);
        return u.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    private static void ShowInfo(int index)
    {
        if (!File.Exists(ResultsFile)) throw new InvalidOperationException("Primero ejecuta get search <nombre>.");
        var state = JsonSerializer.Deserialize<SearchState>(File.ReadAllText(ResultsFile))
                    ?? throw new InvalidOperationException("No se pudo leer la búsqueda guardada.");
        if (index < 1 || index > state.Results.Count) throw new ArgumentOutOfRangeException(nameof(index), "Número fuera del rango.");
        var item = state.Results[index - 1];
        Console.WriteLine($"Búsqueda: {state.Query}\nTítulo: {item.Title}\nURL: {item.Url}\nFuente: {item.Source}");
        Console.WriteLine("Verifica manualmente que el dominio sea el oficial del desarrollador.");
    }

    private static async Task DownloadAsync(string url, bool install)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !string.IsNullOrEmpty(uri.UserInfo) || !uri.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Se requiere una URL HTTPS directa que termine en .exe.");

        Console.WriteLine($"Dominio: {uri.Host}");
        Console.WriteLine("Comprueba que sea el dominio oficial del desarrollador.");
        if (!Confirm("¿Descargar este instalador?")) return;

        string fileName = Path.GetFileName(uri.LocalPath);
        fileName = Regex.Replace(fileName, @"[^a-zA-Z0-9._-]", "_");
        string destination = Path.Combine(Downloads, $"{DateTime.UtcNow:yyyyMMddHHmmss}-{fileName}");
        using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        await using (var input = await response.Content.ReadAsStreamAsync())
        await using (var output = File.Create(destination))
            await input.CopyToAsync(output);

        var info = new FileInfo(destination);
        if (info.Length < 1024) { File.Delete(destination); throw new InvalidDataException("El archivo descargado es demasiado pequeño."); }
        Console.WriteLine($"Descargado: {destination}");

        string status = GetAuthenticodeStatus(destination);
        Console.WriteLine($"Firma Authenticode: {status}");
        if (!install)
        {
            Console.WriteLine("Descarga completada; el instalador no se ejecutó.");
            return;
        }
        if (!string.Equals(status, "Valid", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("GET no ejecutará el archivo porque no tiene una firma Authenticode válida.");
            return;
        }
        if (!Confirm("¿Ejecutar el instalador firmado?")) return;

        var process = Process.Start(new ProcessStartInfo(destination) { UseShellExecute = true });
        if (process is null) throw new InvalidOperationException("Windows no pudo iniciar el instalador.");
        Console.WriteLine("Instalador iniciado. Sigue las instrucciones de su ventana.");
        Console.WriteLine("GET no fuerza opciones silenciosas ni eleva permisos automáticamente.");
    }

    private static string GetAuthenticodeStatus(string path)
    {
        string escaped = path.Replace("'", "''");
        string command = $"(Get-AuthenticodeSignature -LiteralPath '{escaped}').Status.ToString()";
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(command);
        using var p = Process.Start(psi);
        if (p is null) return "Unknown";
        string output = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit(10000);
        return output.Length == 0 ? "Unknown" : output;
    }

    private static bool Confirm(string prompt)
    {
        Console.Write($"{prompt} [s/N]: ");
        string? answer = Console.ReadLine();
        return answer?.Trim().ToLowerInvariant() is "s" or "si" or "sí";
    }

    private sealed record SearchState(string Query, DateTimeOffset Saved, List<SearchResult> Results);
}
