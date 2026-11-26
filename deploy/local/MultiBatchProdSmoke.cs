using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
var baseUrl = args.ElementAtOrDefault(0) ?? "https://infis-agente-validacao-ecd.vercel.app";

var token = Environment.GetEnvironmentVariable("SOFIA_A2A_TOKEN");
if (string.IsNullOrWhiteSpace(token))
{
    var envFile = Path.Combine(repo, "deploy", "local", "supabase.env");
    foreach (var line in File.ReadLines(envFile))
    {
        if (line.StartsWith("SOFIA_A2A_TOKEN=", StringComparison.Ordinal))
        {
            token = line["SOFIA_A2A_TOKEN=".Length..].Trim();
            break;
        }
    }
}

if (string.IsNullOrWhiteSpace(token))
{
    Console.Error.WriteLine("SOFIA_A2A_TOKEN ausente");
    return 1;
}

var names = new[]
{
    "ECD_002_VOLUME.txt",
    "ECD_004_ENCERRAMENTO.txt",
    "ERRO_02_DATA_INVALIDA.txt",
    "ERRO_04_CONTA_INEXISTENTE.txt",
    "ERRO_06_NATUREZA_CONTA_INVALIDA.txt",
};

var documentos = new JsonArray();
foreach (var name in names)
{
    var texto = await File.ReadAllTextAsync(Path.Combine(repo, "ecds-teste", name), Encoding.UTF8);
    documentos.Add(new JsonObject
    {
        ["idDocumento"] = Path.GetFileNameWithoutExtension(name),
        ["nome"] = name,
        ["texto"] = texto,
    });
}

var solicitacao = new JsonObject
{
    ["versaoContrato"] = "1.0",
    ["idExecucao"] = Guid.NewGuid().ToString(),
    ["idSolicitacao"] = Guid.NewGuid().ToString(),
    ["usuario"] = new JsonObject { ["nome"] = "Smoke lote SOFIA" },
    ["pergunta"] = "Validar lote ECD",
    ["documentos"] = documentos,
};

var envelope = new JsonObject
{
    ["jsonrpc"] = "2.0",
    ["id"] = "prod-lote-5",
    ["method"] = "message/send",
    ["params"] = new JsonObject
    {
        ["message"] = new JsonObject
        {
            ["role"] = "user",
            ["messageId"] = Guid.NewGuid().ToString(),
            ["parts"] = new JsonArray
            {
                new JsonObject { ["kind"] = "text", ["text"] = solicitacao.ToJsonString() },
            },
        },
    },
};

using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

var sw = System.Diagnostics.Stopwatch.StartNew();
var content = new StringContent(envelope.ToJsonString(), Encoding.UTF8, "application/json");
var response = await http.PostAsync($"{baseUrl.TrimEnd('/')}/a2a", content);
var body = await response.Content.ReadAsStringAsync();
sw.Stop();

Console.WriteLine($"HTTP {(int)response.StatusCode} em {sw.ElapsedMilliseconds} ms");

using var doc = JsonDocument.Parse(body);
if (doc.RootElement.TryGetProperty("error", out var err))
{
    Console.WriteLine(err.GetProperty("message").GetString());
    return 1;
}

var resultadoText = doc.RootElement.GetProperty("result").GetProperty("artifacts")[0]
    .GetProperty("parts")[0].GetProperty("text").GetString()!;
using var resultado = JsonDocument.Parse(resultadoText);
var root = resultado.RootElement;

var status = root.GetProperty("status").GetString();
var achados = root.GetProperty("achados");
Console.WriteLine($"status={status} achados={achados.GetArrayLength()}");
Console.WriteLine($"idValidacoesInternas={root.GetProperty("idValidacoesInternas").GetArrayLength()}");

foreach (var a in achados.EnumerateArray())
{
    var docs = string.Join(", ", a.GetProperty("idDocumentos").EnumerateArray().Select(e => e.GetString()));
    var desc = a.GetProperty("descricao").GetString() ?? "";
    if (desc.Length > 120)
    {
        desc = desc[..120] + "...";
    }

    Console.WriteLine($"  - [{a.GetProperty("severidade").GetString()}] doc={docs} | {desc}");
}

return achados.GetArrayLength() >= 3 ? 0 : 1;
