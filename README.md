# ITSM

Система управления ИТ-услугами: заявки и SLA, активы, каталог услуг, пользователи и роли, отчёты и работа с несколькими тенантами.

## Содержание

- [Возможности](#возможности)
- [Технологии](#технологии)
- [Быстрый запуск через Docker](#быстрый-запуск-через-docker)
- [Локальная разработка](#локальная-разработка)
- [Тесты](#тесты)
- [API и документация](#api-и-документация)
- [Скриншоты](#скриншоты)
- [Структура проекта](#структура-проекта)

## Возможности

- Управление обращениями: регистрация, назначение, статусы и история.
- SLA, правила эскалации и настройки Service Desk.
- Учёт ИТ-активов, классы активов и справочники.
- Пользователи, роли, аутентификация и разграничение доступа.
- Мультитенантность, шаблоны форм, уведомления и отчёты.

## Технологии

| Часть | Технологии |
| --- | --- |
| Backend | ASP.NET Core / .NET 9, Entity Framework Core |
| Frontend | Angular 22, TypeScript |
| База данных | PostgreSQL 16 |
| Локальный запуск | Docker Compose |

## Быстрый запуск через Docker

Нужны Docker с поддержкой Compose и доступ к сети для загрузки образов.

Из корня репозитория создайте локальные файлы окружения:

```powershell
Copy-Item .env.example .env
```

Откройте `.env` и задайте собственные пароли и секреты вместо значений `replace_...`. Затем запустите приложение:

```powershell
docker compose up --build -d
```

После запуска:

| Сервис | Адрес |
| --- | --- |
| Frontend | <http://localhost:4200> |
| Backend API | <http://localhost:5062> |

Настройки портов, PostgreSQL и backend находятся в одном корневом `.env`. При запуске через Compose API подключается к сервису базы данных внутри Docker-сети; значения `POSTGRES_HOST`, `POSTGRES_PORT` и локальная строка подключения для API переопределяются автоматически. Frontend сейчас обращается к API по адресу `http://localhost:5062/api`; если меняете `BACKEND_PORT`, обновите также `frontend/src/environments/environment.ts` и пересоберите frontend.

Полезные команды:

```powershell
docker compose logs -f backend
docker compose down
```

Данные PostgreSQL сохраняются в Docker volume `postgres_data` и переживают остановку контейнеров.

## Локальная разработка

Нужны .NET SDK 9, Node.js 22+ и Docker Compose. Compose используется для запуска PostgreSQL; backend и frontend запускаются локально.

1. Создайте `.env` в корне из `.env.example`. Для локального запуска оставьте `POSTGRES_HOST=localhost` и `POSTGRES_PORT=5433`.
2. Запустите PostgreSQL из корня репозитория:

   ```powershell
   docker compose up -d postgres
   ```

3. В отдельном терминале запустите API из папки `backend`:

   ```powershell
   Set-Location backend
   dotnet run --project itsm.WebApi\itsm.WebApi.csproj --urls http://localhost:5062
   ```

   При запуске API применяет ожидающие миграции базы данных автоматически.

4. В другом терминале установите зависимости и запустите frontend:

   ```powershell
   Set-Location frontend
   npm ci
   npm start
   ```

   Приложение будет доступно по адресу <http://localhost:4200>.

При локальном запуске API автоматически находит корневой `.env`. Не задавайте `ConnectionStrings__DefaultConnection`, если хотите, чтобы API использовал параметры `POSTGRES_*`.

## Тесты

Запуск backend-тестов из корня репозитория:

```powershell
dotnet test backend\itsm.sln
```

Frontend-тесты:

```powershell
npm --prefix frontend ci
npm --prefix frontend test
```

Вспомогательные E2E- и нагрузочные скрипты находятся в `scripts`. Для smoke E2E-теста авторизации нужны Node.js, Playwright, работающие frontend и API, а также тестовый пользователь с настроенной двухфакторной аутентификацией. Инструкции: [`scripts/TestRunner/README.md`](scripts/TestRunner/README.md).

## API и документация

- В Development-окружении Scalar UI доступен по адресу <http://localhost:5062/scalar>, OpenAPI — <http://localhost:5062/openapi/v1.json>.
- Модульная спецификация API: [`openapi/`](openapi/README.md).
- Собранный контракт: [`API_CONTRACT.json`](API_CONTRACT.json).
- Руководства проекта: [`JWT_MULTI_ROLE_GUIDE.md`](JWT_MULTI_ROLE_GUIDE.md), [`sla_specification.md`](sla_specification.md).

## Скриншоты

Скриншоты можно добавить в `docs/screenshots/`, затем заменить подписи ниже на изображения. Рекомендуется использовать PNG или WebP и не включать в снимки реальные персональные данные.

| Экран | Файл |
| --- | --- |
| Главная панель / обзор | `docs/screenshots/dashboard.png` |
| Список и карточка заявки | `docs/screenshots/tickets.png` |
| Управление активами | `docs/screenshots/assets.png` |

## Структура проекта

```text
backend/                 ASP.NET Core API, доменная логика и тесты
frontend/                Angular-приложение
openapi/                 Модульная OpenAPI-спецификация
scripts/                 E2E-, нагрузочные и вспомогательные скрипты
docker-compose.yml       Локальная конфигурация Docker Compose
docker-compose.prod.yml  Запуск с опубликованными Docker-образами
```

## Переменные окружения и безопасность

- `.env.example` содержит настройки портов, PostgreSQL, backend и вспомогательных скриптов. Скопируйте его один раз в корневой `.env`.
- Файлы `.env` исключены из Git. Не коммитьте в репозиторий реальные ключи, пароли и учетные данные.
- Для production задайте `ASPNETCORE_ENVIRONMENT=Production`, уникальные сильные значения `Jwt__Key` и `Encryption__Key`, а также отдельные учетные данные PostgreSQL. Заполните все `InitialAdmin__...`: они используются для создания стартовых администратора тенанта и владельца, только если в базе ещё нет пользователей.
- `docker-compose.prod.yml` запускает образы из GitHub Container Registry; перед запуском подготовьте корневой `.env` и проверьте production-настройки.
