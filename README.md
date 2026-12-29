```
# LocalRagAgent

Локальный RAG-ассистент на .NET 9, который читает документы, ищет релевантный контекст в векторной базе Qdrant и формирует ответ с помощью локальной модели Ollama. Работает полностью без доступа в интернет.

## Как это работает

1. **Индексация**: файл → разбиение на чанки → эмбеддинги → сохранение в Qdrant.
2. **Запрос**: вопрос → эмбеддинг → поиск Top-K в Qdrant → передача контекста в Ollama → ответ → сохранение в JSON.

## Стек

- **.NET 9** (C#, консольное приложение)
- **Qdrant** — векторная база данных (gRPC, `localhost:6334`)
- **Ollama** — локальный запуск моделей
  - `nomic-embed-text` — эмбеддинги (768 измерений)
  - `llama3.2:3b` — chat-модель для анализа
- **Qdrant.Client 1.21.0**, **OllamaSharp 5.4.25**, **Microsoft.SemanticKernel.Connectors.Ollama**
- **System.Text.Json** — сохранение результатов

## Требования

- Windows 10/11 (или Linux/macOS)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (для Qdrant)
- [Ollama](https://ollama.com/download) (для локальных моделей)

## Шаг 1. Запуск Qdrant

Откройте терминал и выполните:

```bash
docker run -d --name qdrant -p 6333:6333 -p 6334:6334 -v qdrant_storage:/qdrant/storage qdrant/qdrant
```
