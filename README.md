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

Проверьте, что Qdrant работает:

```bash
curl http://localhost:6333
```

Веб-интерфейс: `http://localhost:6333/dashboard`

> Порт `6333` — HTTP API, порт `6334` — gRPC (используется приложением).

## Шаг 2. Установка Ollama и моделей

1. Установите Ollama с [официального сайта](https://ollama.com/download). После установки приложение Ollama запускается в фоне автоматически.
2. Откройте **новый** терминал и проверьте:

```bash
ollama --version
```

3. Скачайте модели (интернет нужен только на этом шаге — один раз):

```bash
ollama pull nomic-embed-text
ollama pull llama3.2:3b
```

4. Убедитесь, что модели на месте:

```bash
ollama list
```

В списке должны быть `nomic-embed-text` и `llama3.2:3b`.

> Если команда `ollama` не распознаётся, но приложение Ollama запущено, проверьте локальный API: `curl http://localhost:11434/api/version`. Если ответ есть — можно продолжать.

## Шаг 3. Клонирование и сборка

```bash
git clone https://github.com/nayupov/localRagAgent.git
cd localRagAgent
dotnet build
```

## Шаг 4. Настройка

Файл `appsettings.json` в корне проекта:

```json
{
  "Ollama": {
    "Endpoint": "http://localhost:11434",
    "EmbeddingModel": "nomic-embed-text",
    "ChatModel": "llama3.2:3b"
  },
  "Qdrant": {
    "Host": "localhost",
    "Port": 6334
  }
}
```

Если вы изменили адреса или имена моделей — поправьте соответствующие поля.

## Шаг 5. Использование

### Индексация файла

```bash
dotnet run -- index --path "./test.txt" --collection knowledge
```

Приложение прочитает файл, разобьёт его на чанки, получит эмбеддинги и сохранит точки в Qdrant.

Проверьте результат в дашборде: `http://localhost:6333/dashboard` → коллекция `knowledge` → `points_count` > 0.

> **Повторная индексация** перезаписывает существующие точки (UUID детерминирован), дублей не создаётся.

### Одноразовый запрос

```bash
dotnet run -- analyze --query "Что такое RAG?" --save "./result.json"
```

### Интерактивный диалог

```bash
dotnet run
# или
dotnet run -- chat
```

Каждый вопрос обрабатывается независимо, результат автоматически сохраняется в JSON в папку `Output`. Доступны команды `/help`, `/exit`, `/quit`, `/выход`.

## Проверка работы

**Вопрос по документу** — агент должен ответить, опираясь на текст:

```bash
dotnet run -- analyze --query "Что такое RAG?" --save "./result1.json"
```

**Вопрос вне документа** — агент должен ответить фразой «В предоставленном контексте нет информации для ответа на этот вопрос»:

```bash
dotnet run -- analyze --query "Сколько стоит подписка на Qdrant Cloud?" --save "./result2.json"
```

## Офлайн-режим

После того как модели Ollama скачаны, а образ Qdrant загружен, приложение работает без интернета.

Для переноса на другую машину:

1. **Приложение**: опубликуйте как self-contained:

```bash
dotnet publish -c Release -r win-x64 --self-contained true -o ./publish
```

2. **Qdrant**: сохраните образ и перенесите:

```bash
docker save -o qdrant.tar qdrant/qdrant
# на целевой машине:
docker load -i qdrant.tar
```

3. **Модели Ollama**: скопируйте папку `%USERPROFILE%\.ollama\models` на целевую машину.

## Устранение неполадок

| Ошибка | Причина | Решение |
|---|---|---|
| `Connection refused (localhost:6334)` | Qdrant не запущен | `docker start qdrant` |
| `Connection refused (localhost:11434)` | Ollama не запущена | Запустите приложение Ollama |
| `model '...' not found` | Модель не скачана | `ollama pull <model>` |
| `Vector dimension error` | Размерность коллекции ≠ 768 | Пересоздайте коллекцию `knowledge` |
| `Could not find file` | Неверный путь | Проверьте путь через `Get-ChildItem` |

## Структура проекта

```text
LocalRagAgent/
├── Ingestion/     # FileReader, Chunker, Indexer
├── Retrieval/     # Embedder, Searcher
├── Analysis/      # LlmAnalyzer
├── Output/        # ResultSaver
├── Program.cs     # CLI
└── appsettings.json
```

## Ограничения

- Поддерживаются `.txt` и `.md`.
- Один вектор на чанк, косинусная близость; гибридного поиска и reranker нет.
- Диалоговый режим не хранит историю.

## Разработка с использованием AI-инструментов

Код проекта написан с помощью AI-инструментов: DeepSeek Harness с плагином `dotnet-skills` и облачной модели DeepSeek. Готовое приложение работает полностью офлайн — на локальных Ollama и Qdrant.

## Лицензия

Проект распространяется без лицензии. Если планируете использовать его в коммерческих целях — добавьте подходящую лицензию.
