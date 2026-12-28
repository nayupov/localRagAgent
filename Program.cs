using System.Globalization;
using LocalRagAgent.Analysis;
using LocalRagAgent.Ingestion;
using LocalRagAgent.Output;
using LocalRagAgent.Retrieval;
using Microsoft.Extensions.Configuration;
using Qdrant.Client;

namespace LocalRagAgent;

internal static class Program
{
    private const string IndexCommand = "index";
    private const string AnalyzeCommand = "analyze";
    private const string ChatCommand = "chat";

    public static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && IsHelp(args[0]))
        {
            PrintUsage(Console.Out);
            return 0;
        }

        try
        {
            if (args.Length == 0)
            {
                return await RunChatAsync([]);
            }

            switch (args[0].ToLowerInvariant())
            {
                case ChatCommand:
                    return args.Length > 1 && IsHelp(args[1])
                        ? ShowHelp()
                        : await RunChatAsync(args[1..]);

                case IndexCommand:
                    return args.Length > 1 && IsHelp(args[1])
                        ? ShowHelp()
                        : await RunIndexAsync(args[1..]);

                case AnalyzeCommand:
                    return args.Length > 1 && IsHelp(args[1])
                        ? ShowHelp()
                        : await RunAnalyzeAsync(args[1..]);

                default:
                    throw new CliUsageException($"Неизвестная команда «{args[0]}».");
            }
        }
        catch (CliUsageException exception)
        {
            Console.Error.WriteLine($"Ошибка: {exception.Message}");
            Console.Error.WriteLine();
            PrintUsage(Console.Error);
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Ошибка: {exception.Message}");
            return 1;
        }
    }

    private static async Task<int> RunIndexAsync(string[] args)
    {
        var options = ParseOptions(args, "--path", "--collection");
        var filePath = Path.GetFullPath(options["--path"]);
        var collectionName = options["--collection"].Trim();
        var configuration = LoadConfiguration();

        var text = await new FileReader().ReadAsync(filePath);
        var chunks = new Chunker().Chunk(text, filePath);

        using var embedder = CreateEmbedder(configuration);
        using var qdrant = CreateQdrantClient(configuration);
        var indexer = new Indexer(qdrant, embedder, collectionName: collectionName);

        await indexer.UpsertAsync(chunks);

        Console.WriteLine($"Проиндексировано чанков: {chunks.Count}");
        Console.WriteLine($"Файл: {filePath}");
        Console.WriteLine($"Коллекция: {collectionName}");
        return 0;
    }

    private static async Task<int> RunAnalyzeAsync(string[] args)
    {
        var options = ParseOptions(args, "--query", "--save");
        var query = options["--query"];
        var savePath = Path.GetFullPath(options["--save"]);

        if (Path.EndsInDirectorySeparator(savePath) || Directory.Exists(savePath))
        {
            throw new CliUsageException("Параметр --save должен указывать на JSON-файл.");
        }

        var configuration = LoadConfiguration();
        var ollamaEndpoint = GetOllamaEndpoint(configuration);

        using var embedder = CreateEmbedder(configuration);
        using var qdrant = CreateQdrantClient(configuration);
        using var analyzer = new LlmAnalyzer(configuration, ollamaEndpoint);

        var searcher = new Searcher(qdrant, embedder);
        var saver = new ResultSaver();
        var (analysis, savedPath) = await ProcessQuestionAsync(
            query,
            searcher,
            analyzer,
            saver,
            savePath);

        Console.WriteLine(analysis);
        Console.WriteLine();
        Console.WriteLine($"Результат сохранён: {savedPath}");
        return 0;
    }

    private static async Task<int> RunChatAsync(string[] args)
    {
        if (args.Length > 0)
        {
            throw new CliUsageException($"Неизвестный параметр «{args[0]}» для команды chat.");
        }

        var configuration = LoadConfiguration();
        var ollamaEndpoint = GetOllamaEndpoint(configuration);

        using var embedder = CreateEmbedder(configuration);
        using var qdrant = CreateQdrantClient(configuration);
        using var analyzer = new LlmAnalyzer(configuration, ollamaEndpoint);

        var searcher = new Searcher(qdrant, embedder);
        var saver = new ResultSaver();

        Console.WriteLine("Режим диалога. Введите вопрос и нажмите Enter.");
        Console.WriteLine($"Результаты автоматически сохраняются в: {saver.OutputDirectory}");
        PrintChatHelp();
        Console.WriteLine();

        while (true)
        {
            Console.Write("Вы: ");
            var input = await Console.In.ReadLineAsync();
            if (input is null)
            {
                Console.WriteLine();
                break;
            }

            var question = input.Trim();
            if (question.Length == 0)
            {
                continue;
            }

            if (IsExitCommand(question))
            {
                break;
            }

            if (IsChatHelpCommand(question))
            {
                PrintChatHelp();
                continue;
            }

            if (question.StartsWith('/'))
            {
                Console.WriteLine("Неизвестная команда. Введите /help для списка команд.");
                continue;
            }

            try
            {
                var (analysis, savedPath) = await ProcessQuestionAsync(
                    question,
                    searcher,
                    analyzer,
                    saver,
                    savePath: null);

                Console.WriteLine();
                Console.WriteLine("Ассистент:");
                Console.WriteLine(analysis);
                Console.WriteLine();
                Console.WriteLine($"JSON: {savedPath}");
                Console.WriteLine();
            }
            catch (Exception exception)
            {
                Console.WriteLine();
                Console.Error.WriteLine($"Ошибка при обработке вопроса: {exception.Message}");
                Console.WriteLine("Можно задать следующий вопрос.");
                Console.WriteLine();
            }
        }

        Console.WriteLine("Диалог завершён.");
        return 0;
    }

    private static async Task<(string Analysis, string SavedPath)> ProcessQuestionAsync(
        string query,
        Searcher searcher,
        LlmAnalyzer analyzer,
        ResultSaver saver,
        string? savePath,
        CancellationToken cancellationToken = default)
    {
        var hits = await searcher.SearchWithScoresAsync(query, cancellationToken: cancellationToken);
        var analysis = await analyzer.AnalyzeAsync(
            query,
            hits.Select(hit => hit.Chunk),
            cancellationToken);

        var savedPath = savePath is null
            ? await saver.SaveAsync(query, hits, analysis, cancellationToken)
            : await saver.SaveToFileAsync(savePath, query, hits, analysis, cancellationToken);

        return (analysis, savedPath);
    }

    private static Dictionary<string, string> ParseOptions(string[] args, params string[] requiredOptions)
    {
        var allowedOptions = new HashSet<string>(requiredOptions, StringComparer.Ordinal);
        var options = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var i = 0; i < args.Length; i += 2)
        {
            var option = args[i];
            if (!allowedOptions.Contains(option))
            {
                throw new CliUsageException($"Неизвестный параметр «{option}».");
            }

            if (i + 1 >= args.Length)
            {
                throw new CliUsageException($"Для параметра «{option}» не указано значение.");
            }

            if (options.ContainsKey(option))
            {
                throw new CliUsageException($"Параметр «{option}» указан несколько раз.");
            }

            var value = args[i + 1];
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new CliUsageException($"Значение параметра «{option}» не должно быть пустым.");
            }

            options.Add(option, value);
        }

        foreach (var option in requiredOptions)
        {
            if (!options.ContainsKey(option))
            {
                throw new CliUsageException($"Не указан обязательный параметр «{option}».");
            }
        }

        return options;
    }

    private static IConfiguration LoadConfiguration()
    {
        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
            .Build();
    }

    private static string GetOllamaEndpoint(IConfiguration configuration)
    {
        var endpoint = configuration["Ollama:Endpoint"];
        return string.IsNullOrWhiteSpace(endpoint) ? Embedder.DefaultEndpoint : endpoint;
    }

    private static Embedder CreateEmbedder(IConfiguration configuration)
    {
        var model = configuration["Ollama:EmbeddingModel"];
        if (string.IsNullOrWhiteSpace(model))
        {
            model = Embedder.DefaultModel;
        }

        return new Embedder(GetOllamaEndpoint(configuration), model);
    }

    private static QdrantClient CreateQdrantClient(IConfiguration configuration)
    {
        var host = configuration["Qdrant:Host"];
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new InvalidOperationException("В конфигурации не задан адрес Qdrant (Qdrant:Host).");
        }

        var portText = configuration["Qdrant:Port"];
        if (!int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535)
        {
            throw new InvalidOperationException("В конфигурации не задан корректный порт Qdrant (Qdrant:Port).");
        }

        return new QdrantClient(host.Trim(), port);
    }

    private static bool IsHelp(string value)
    {
        return value is "--help" or "-h" or "/?";
    }

    private static bool IsExitCommand(string value)
    {
        return value.Equals("/exit", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("/quit", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("/выход", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("quit", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsChatHelpCommand(string value)
    {
        return value.Equals("/help", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("/справка", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("help", StringComparison.OrdinalIgnoreCase);
    }

    private static void PrintChatHelp()
    {
        Console.WriteLine("Команды диалога:");
        Console.WriteLine("  /help, /справка — показать эту справку.");
        Console.WriteLine("  /exit, /quit, /выход — завершить диалог.");
        Console.WriteLine("Каждый вопрос обрабатывается независимо и сохраняется в отдельный JSON.");
    }

    private static int ShowHelp()
    {
        PrintUsage(Console.Out);
        return 0;
    }

    private static void PrintUsage(TextWriter writer)
    {
        writer.WriteLine("Использование:");
        writer.WriteLine("  LocalRagAgent chat");
        writer.WriteLine("  LocalRagAgent index --path <файл> --collection knowledge");
        writer.WriteLine("  LocalRagAgent analyze --query \"<вопрос>\" --save <путь>");
        writer.WriteLine();
        writer.WriteLine("Без аргументов запускается режим диалога.");
        writer.WriteLine();
        writer.WriteLine("Команды:");
        writer.WriteLine("  chat     Задать несколько вопросов подряд в интерактивном режиме.");
        writer.WriteLine("  index    Прочитать .txt/.md, разбить на чанки и сохранить в Qdrant.");
        writer.WriteLine("  analyze  Найти контекст, получить ответ Ollama и сохранить JSON.");
    }

    private sealed class CliUsageException : Exception
    {
        public CliUsageException(string message)
            : base(message)
        {
        }
    }
}
