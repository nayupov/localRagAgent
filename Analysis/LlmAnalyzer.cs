using System.Text;
using LocalRagAgent.Ingestion;
using LocalRagAgent.Retrieval;
using Microsoft.Extensions.Configuration;
using OllamaSharp;
using OllamaSharp.Models.Chat;

namespace LocalRagAgent.Analysis;

/// <summary>
/// Формирует RAG-запрос и получает ответ chat-модели Ollama.
/// </summary>
public sealed class LlmAnalyzer : IDisposable
{
    public const string DefaultEndpoint = Embedder.DefaultEndpoint;
    public const string ChatModelConfigKey = "Ollama:ChatModel";
    public const string SystemInstruction =
        """
        Ты — аналитический помощник. Отвечай строго на русском языке.
        Отвечай строго только на основе предоставленного контекста.
        Не используй латинские буквы, кроме имён собственных (Qdrant, Ollama, LocalRagAgent, RAG, JSON, .NET).
        Не смешивай языки.
        Не выдумывай факты, числа, цены, даты.
        Не пиши код.
        Не используй угловые скобки < >, квадратные скобки [ ] и сноски.
        Не дублируй вопрос.
        Отвечай связным текстом.
        Если в контексте есть информация, пусть даже в другой формулировке, — используй её и ответь.
        Фразу «В предоставленном контексте нет информации для ответа на этот вопрос.» используй только если в контексте действительно нет ничего по теме вопроса.
        """;

    private readonly OllamaApiClient _client;
    private readonly bool _ownsClient;
    private readonly string _model;

    /// <summary>
    /// Имя chat-модели, полученное из конфигурации.
    /// </summary>
    public string Model => _model;

    /// <summary>
    /// Создаёт анализатор для локального сервера Ollama. Имя chat-модели
    /// читается из ключа <see cref="ChatModelConfigKey"/>.
    /// </summary>
    /// <param name="configuration">Конфигурация приложения.</param>
    /// <param name="endpoint">Адрес сервера Ollama.</param>
    public LlmAnalyzer(IConfiguration configuration, string endpoint = DefaultEndpoint)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);

        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException(
                "Адрес Ollama должен быть абсолютным HTTP- или HTTPS-адресом.",
                nameof(endpoint));
        }

        _model = ReadChatModel(configuration);
        _client = new OllamaApiClient(uri, _model);
        _ownsClient = true;
    }

    /// <summary>
    /// Создаёт анализатор с заранее настроенным клиентом Ollama.
    /// Имя chat-модели всё равно берётся из конфигурации.
    /// Переданный клиент не освобождается при вызове <see cref="Dispose"/>.
    /// </summary>
    /// <param name="configuration">Конфигурация приложения.</param>
    /// <param name="client">Клиент Ollama.</param>
    public LlmAnalyzer(IConfiguration configuration, OllamaApiClient client)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(client);

        _model = ReadChatModel(configuration);
        _client = client;
        _ownsClient = false;
    }

    /// <summary>
    /// Собирает сообщения системной инструкции, контекста и вопроса,
    /// отправляет их в Ollama chat API и возвращает текст ответа модели.
    /// </summary>
    /// <param name="question">Вопрос пользователя.</param>
    /// <param name="context">Чанки, найденные для формирования контекста.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Текст ответа chat-модели.</returns>
    /// <exception cref="ArgumentException">Вопрос или текст чанка пуст.</exception>
    /// <exception cref="InvalidOperationException">Ollama вернула ответ без текста.</exception>
    public async Task<string> AnalyzeAsync(
        string question,
        IEnumerable<Chunk> context,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentNullException.ThrowIfNull(context);

        var chunks = new List<Chunk>();
        foreach (var chunk in context)
        {
            if (chunk is null)
            {
                throw new ArgumentException("Контекст не должен содержать null.", nameof(context));
            }

            if (string.IsNullOrWhiteSpace(chunk.Text))
            {
                throw new ArgumentException("Текст чанка в контексте не должен быть пустым.", nameof(context));
            }

            chunks.Add(chunk);
        }

        var request = new ChatRequest
        {
            Model = _model,
            Messages =
            [
                new Message(ChatRole.System, SystemInstruction),
                new Message(ChatRole.User, BuildUserPrompt(question, chunks)),
            ],
            Stream = false,
        };

        var answer = new StringBuilder();

        await foreach (var response in _client.ChatAsync(request, cancellationToken).WithCancellation(cancellationToken))
        {
            var content = response?.Message?.Content;
            if (!string.IsNullOrEmpty(content))
            {
                answer.Append(content);
            }
        }

        var answerText = answer.ToString();
        if (string.IsNullOrWhiteSpace(answerText))
        {
            throw new InvalidOperationException("Ollama вернула пустой ответ chat-модели.");
        }

        return answerText;
    }

    private static string ReadChatModel(IConfiguration configuration)
    {
        var model = configuration[ChatModelConfigKey]?.Trim();
        if (string.IsNullOrWhiteSpace(model))
        {
            throw new InvalidOperationException(
                $"В конфигурации не задана chat-модель Ollama (ключ «{ChatModelConfigKey}»).");
        }

        return model;
    }

    private static string BuildUserPrompt(string question, IReadOnlyList<Chunk> chunks)
    {
        var prompt = new StringBuilder();
        prompt.Append("Контекст:\n\n");

        if (chunks.Count == 0)
        {
            prompt.Append("(контекст отсутствует)\n\n");
        }
        else
        {
            for (var i = 0; i < chunks.Count; i++)
            {
                prompt.Append('[').Append(i + 1).Append("]\n");
                prompt.Append(chunks[i].Text).Append("\n\n");
            }
        }

        prompt.Append("Вопрос:\n").Append(question);
        return prompt.ToString();
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _client.Dispose();
        }
    }
}
