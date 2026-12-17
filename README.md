# QuizProject

Сервис викторин в реальном времени для курса «Бэкенд-разработка от Контура». Ведущий создаёт викторину и запускает игру. Игроки входят по PIN, отвечают на вопросы и получают очки за скорость правильного ответа.

Стек — ASP.NET Core 10, MongoDB, RabbitMQ с MassTransit, SignalR, Docker и Kubernetes. Материалы курса лежат в [docs/](docs/).

## Локальный запуск

Нужен Docker с Compose. Команды выполняются из корня репозитория.

```bash
make up
docker compose ps
```

`make up` создаёт `.env` из `.env.example`, если файла ещё нет, затем собирает и запускает контейнеры. На Windows без `make` используйте PowerShell.

```powershell
if (-not (Test-Path .env)) { Copy-Item .env.example .env }
docker compose up -d --build
docker compose ps
```

| Адрес | Назначение |
|---|---|
| [localhost:8080/host.html](http://localhost:8080/host.html) | Интерфейс ведущего |
| [localhost:8080/play.html](http://localhost:8080/play.html) | Интерфейс игрока |
| [localhost:8080/docs](http://localhost:8080/docs) | Scalar и OpenAPI |
| [localhost:15672](http://localhost:15672) | RabbitMQ Management |
| [localhost:16686](http://localhost:16686) | Jaeger |
| [localhost:9090](http://localhost:9090) | Prometheus |
| `mongodb://localhost:27018` | MongoDB с хоста |

Порт Gateway задаётся через `GATEWAY_PORT` в `.env`. После пересборки контейнера API или Realtime перезапустите Gateway командой `docker compose restart gateway`, чтобы nginx обновил адреса сервисов. `make down` останавливает Compose, `make clean` также удаляет тома с данными.

Для отладки из IDE выполните `make infra` и запустите сервисы с профилем `http`. API слушает порт `5100`, Worker — `5200`, Realtime — `5300`. Настройки разработки находятся в `appsettings.Development.json` каждого сервиса.

## Тесты

Для .NET-тестов нужен SDK 10. Интеграционные тесты запускают MongoDB и RabbitMQ через Testcontainers. REST smoke-тест использует Python 3 и уже работающее приложение.

```bash
make test-unit
make test-integration
python3 scripts/smoke.py http://localhost:8080
```

`make test` запускает оба набора .NET-тестов. Smoke-тест проходит игровой цикл через REST, в том числе проверяет таймер, очки и статистику. Доставку уведомлений SignalR можно проверить в двух окнах браузера через интерфейсы ведущего и игрока.

## Kubernetes и CI/CD

### Minikube

```bash
minikube start --driver=docker
bash deploy/k8s/deploy.sh up
kubectl --context minikube -n quiz get pods,pvc
kubectl --context minikube -n quiz port-forward svc/gateway 18080:80
```

Приложение доступно на `http://localhost:18080`, пока работает `port-forward`. API, Worker и Gateway работают в двух репликах, Realtime — в одной. MongoDB и RabbitMQ используют StatefulSet с постоянными томами. Манифесты также разворачивают Prometheus, Jaeger, Elasticsearch и Kibana. Подробности запуска и доступа к сервисам есть в [инструкции Kubernetes](deploy/k8s/README.md).

### CI и Yandex Cloud

[CI](.github/workflows/ci.yml) проверяет сборку и форматирование, запускает unit- и интеграционные тесты. На PR он проверяет Docker-сборки API, Worker и Realtime. После успешных проверок на `main` GitHub Actions публикует пять образов в Yandex Container Registry с полным SHA коммита в теге.

[Deploy QuizProject to Yandex Cloud](.github/workflows/deploy-yandex.yml) запускается в GitHub Actions вручную. В `release_sha` передаётся SHA коммита из успешного запуска `publish`. Workflow публикует манифесты как OCI-артефакт `quiz-deploy:yandex`, а [Flux](deploy/yandex/flux-sync.yaml) применяет их в namespace `quiz`. История сгенерированных манифестов хранится в ветке `deploy/yandex`.

Проверка облачного релиза для настроенного контекста `yc-quiz-k8s`.

```powershell
kubectl --context yc-quiz-k8s -n quiz get kustomizations.kustomize.toolkit.fluxcd.io quiz-release
kubectl --context yc-quiz-k8s -n quiz get pods,pvc
```

У `quiz-release` ожидается `Ready=True`. Digest в `Applied revision` должен совпасть с digest артефакта в логе публикации.

## Архитектура

```mermaid
flowchart LR
    Browser["Браузер"] --> GW["nginx Gateway"]
    GW -->|"/api"| API["Quiz.Api"]
    GW -->|"/hubs/game"| RT["Quiz.Realtime"]
    API --> MQ[("RabbitMQ")]
    MQ --> W["Quiz.Worker"]
    W --> MQ
    MQ --> RT
    API --> DB[("MongoDB")]
    W --> DB
    RT --> DB
```

| Компонент | Назначение |
|---|---|
| `Quiz.Api` | JWT для ведущих и токены игроков, CRUD викторин, управление играми, приём ответов и статистика |
| `Quiz.Worker` | Таймеры, переходы между вопросами, пересчёт очков и восстановление зависших игр |
| `Quiz.Realtime` | Подписка на события RabbitMQ и рассылка через SignalR в группы игры |
| `Quiz.Contracts`, `Quiz.Domain` | Контракты сообщений, сущности и бизнес-правила |
| `Quiz.Infrastructure` | MongoDB, MassTransit, JWT, health checks и телеметрия |

API публикует `GameStarted` и `AnswerSubmitted`. Worker открывает вопрос и планирует отложенную команду `CloseQuestion` через RabbitMQ. Вопрос закрывается по таймеру, после последнего ответа или по команде ведущего. Worker сохраняет результат и публикует события для обновления таблицы лидеров. Realtime доставляет их клиентам игры.

Lease в MongoDB ограничивает параллельную обработку одной игры. Условные переходы по фазе и номеру вопроса отсекают устаревшие команды. Worker пересчитывает очки по сохранённым ответам и повторяет публикацию сохранённого результата вопроса при сбое. Фоновая задача восстанавливает зависшие игры и помечает брошенные как `Abandoned`.

В [веб-интерфейсе](web/) ведущий и игроки используют один origin. Realtime работает в одной реплике. Для нескольких реплик потребуется SignalR backplane.

## API и события

Полная схема доступна в Scalar по `/docs`. API возвращает ошибки в формате Problem Details и добавляет заголовок `X-Correlation-Id`.

| Маршрут | Назначение |
|---|---|
| `POST /api/auth/register`, `POST /api/auth/login` | Регистрация и вход ведущего |
| `GET /api/quizzes`, `POST /api/quizzes` | Список и создание викторин |
| `GET`, `PUT`, `DELETE /api/quizzes/{id}` | Чтение, обновление и удаление викторины |
| `POST /api/games`, `GET /api/games` | Создание и история игр ведущего |
| `GET /api/games/{id}` | Состояние игры, в том числе после переподключения |
| `POST /api/games/{id}/start`, `POST /api/games/{id}/next` | Старт и переход между фазами игры |
| `POST /api/games/join`, `POST /api/games/{id}/answers` | Вход игрока по PIN и отправка ответа |
| `GET /api/games/{id}/leaderboard`, `GET /api/games/{id}/stats` | Таблица лидеров и статистика по вопросам для ведущего |

Клиент подключается к `/hubs/game` с токеном и вызывает `JoinGame(gameId)`. Ведущий и игроки получают `PlayerJoined`, `GameStarted`, `QuestionStarted`, `QuestionClosed`, `LeaderboardUpdated` и `GameFinished`. Событие `AnswerProgress` получает ведущий.

### RabbitMQ

MassTransit создаёт fanout exchange для каждого типа сообщения. Очереди с префиксами `worker-` и `realtime-` обслуживают соответствующие сервисы.

| Сообщение | Источник | Очереди |
|---|---|---|
| `PlayerJoined` | API | `realtime-game-events-broadcaster` |
| `GameStarted` | API | `worker-game-started`, `realtime-game-events-broadcaster` |
| `AnswerSubmitted` | API | `worker-answer-submitted`, `realtime-game-events-broadcaster` |
| `QuestionStarted`, `QuestionClosed`, `LeaderboardUpdated`, `GameFinished` | Worker | `realtime-game-events-broadcaster` |
| `CloseQuestion` | Worker по таймеру, API при досрочном закрытии | `worker-close-question` |
| `AdvanceGame` | API | `worker-advance-game` |

Обработчики повторяют обработку временных ошибок. После исчерпания попыток сообщение попадает в `<queue>_error`. `PoisonMessageException` сразу направляет сообщение в очередь ошибок.

### MongoDB

| Коллекция | Данные | Индексы |
|---|---|---|
| `users` | Ведущие и хэши паролей | `ux_login` |
| `quizzes` | Викторины и вопросы | `ix_owner_updated` |
| `games` | Снимок вопросов, PIN, состояние, срок ответа и lease | `ux_pin_active`, `ix_status_lease`, `ix_host_created` |
| `players` | Участники и очки | `ux_game_nickname` |
| `answers` | Ответы, время и начисленные очки | `ux_game_question_player` |
| `game_events` | Журнал игровых событий | `ix_game_at` |

Индексы создаются при старте. Уникальные индексы защищают PIN активных игр, никнеймы внутри игры и ответы игрока на один вопрос.

## Конфигурация и телеметрия

| Переменные | Назначение |
|---|---|
| `Mongo__ConnectionString`, `Mongo__Database` | MongoDB |
| `RabbitMq__Host`, `RabbitMq__Port`, `RabbitMq__VirtualHost`, `RabbitMq__Username`, `RabbitMq__Password`, `RabbitMq__ManagementPort` | RabbitMQ |
| `Jwt__Key` | Ключ подписи JWT от 32 байт |
| `Worker__LeaseTtl`, `Worker__CloseGrace`, `Worker__MaintenanceInterval`, `Worker__StuckAfter`, `Worker__AbandonAfter` | Таймеры и восстановление игр |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Адрес OTLP для экспорта трасс в Jaeger |
| `Logging__Json`, `Logging__Elastic__Url` | Формат stdout и адрес Elasticsearch |

Compose берёт локальные учётные данные из `.env`, Kubernetes — из Secret. Для соединения с Elasticsearch можно передать `Logging__Elastic__Username` и `Logging__Elastic__Password` вместе.

- **Логи.** Serilog пишет в stdout. В Kubernetes настроена отправка в Elasticsearch с просмотром в Kibana через представление `logs-quiz-*`. Трассируемые записи содержат `traceId`.
- **Трассировки.** OpenTelemetry экспортирует в Jaeger операции HTTP, MassTransit и MongoDB. По трассе запроса можно проследить обработку сообщения Worker и работу с MongoDB.
- **Метрики.** Prometheus собирает `/metrics` у API, Worker и Realtime. Среди метрик `answers_submitted_total`, `connected_players_total`, `active_games_total`, `tasks_pending_total` и гистограмма `question_close_lag_seconds`. В Compose дополнительно собираются метрики самого RabbitMQ.

Контейнеры API, Worker и Realtime слушают `0.0.0.0:80` и отдают `/health/live`, `/health/ready` и `/metrics`.
