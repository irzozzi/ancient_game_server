# Развёртывание «Древних» на VPS

Схема для одного VPS с Ubuntu 24.04, одним процессом ASP.NET Core, локальным PostgreSQL и Caddy для HTTPS. Демо и API доступны на одном домене. В командах замените `demo.example.org` на домен проекта. Для показа используйте отдельную базу `ancient_demo`.

## Подготовка

Направьте DNS-запись домена на VPS. Если есть AAAA-запись, IPv6-адрес также должен вести на этот сервер. В правилах доступа VPS разрешите входящие TCP 80 и 443 для Caddy. Порты 5080 и 5432 оставьте доступны только на VPS. SSH ограничьте адресами администраторов.

На сервере установите PostgreSQL, Caddy и SDK, указанный в `global.json`. Если сборка и SQL-скрипт подготовлены отдельно на машине с SDK, серверу достаточно ASP.NET Core Runtime.

```bash
sudo apt update
sudo apt install postgresql caddy dotnet-sdk-10.0
sudo systemctl enable --now postgresql
```

[Установка .NET на Ubuntu](https://learn.microsoft.com/en-us/dotnet/core/install/linux-ubuntu-install?tabs=dotnet10) · [HTTPS в Caddy](https://caddyserver.com/docs/quick-starts/https)

## База данных

На новом сервере откройте `sudo -u postgres psql` и выполните команды ниже. Роль `ancient_demo_owner` владеет схемой и принимает миграции через администратора. Процессу приложения выдайте только доступ к данным.

```sql
CREATE ROLE ancient_demo_owner NOLOGIN;
CREATE ROLE ancient_demo_app LOGIN;
\password ancient_demo_app
CREATE DATABASE ancient_demo OWNER ancient_demo_owner;
REVOKE ALL ON DATABASE ancient_demo FROM PUBLIC;
GRANT CONNECT ON DATABASE ancient_demo TO ancient_demo_app;
\connect ancient_demo
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO ancient_demo_app;
ALTER DEFAULT PRIVILEGES FOR ROLE ancient_demo_owner IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO ancient_demo_app;
ALTER DEFAULT PRIVILEGES FOR ROLE ancient_demo_owner IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO ancient_demo_app;
\quit
```

Для существующей базы с таблицами настройте их владельца и выдайте соответствующие права на существующие таблицы и последовательности. Настройки `ALTER DEFAULT PRIVILEGES` затрагивают только новые объекты. [Права PostgreSQL](https://www.postgresql.org/docs/16/sql-alterdefaultprivileges.html)

## Сборка и миграции

Выполните из корня проверенного Git-коммита. Скрипт миграций создаётся в режиме проектирования и применяется отдельной командой.

```bash
artifact_dir=$(mktemp -d)
release_id=$(git rev-parse --short=12 HEAD)
dotnet tool restore
dotnet publish AncientServer.csproj -c Release -p:UseAppHost=false -o "$artifact_dir/publish"
ANCIENT_EF_DESIGN_TIME=1 dotnet ef migrations script --idempotent \
  --project AncientServer.csproj --configuration Release \
  --output "$artifact_dir/schema.sql"
```

При обновлении заранее остановите службу на время миграции и сохраните дамп текущей базы. Проверьте восстановление дампа на отдельной базе. Храните копию вместе с резервной копией конфигурации и каталога ключей вне VPS в месте с ограниченным доступом.

```bash
sudo systemctl stop ancient-game
(
  set -e
  umask 077
  install -d -m 0700 "$HOME/ancient-game-backups"
  backup_path="$HOME/ancient-game-backups/ancient_demo-$(date -u +%Y%m%dT%H%M%SZ).dump"
  sudo -u postgres pg_dump --format=custom ancient_demo > "$backup_path"
  pg_restore --list "$backup_path" > /dev/null
)
```

На первом запуске база пуста и служба ещё не создана, поэтому начните сразу с применения схемы. При любом обновлении проверьте, что предыдущая команда завершилась успешно, прежде чем запускать следующую.

```bash
sudo -u postgres psql -X -v ON_ERROR_STOP=1 -d ancient_demo \
  -c 'SET ROLE ancient_demo_owner' -f - < "$artifact_dir/schema.sql"
sudo install -d -m 0755 "/opt/ancient-game/releases/$release_id"
sudo cp -R "$artifact_dir/publish/." "/opt/ancient-game/releases/$release_id/"
sudo ln -sfn "/opt/ancient-game/releases/$release_id" /opt/ancient-game/current
```

Оставьте предыдущую сборку на время проверки. Если новая версия меняет схему так, что старая сборка с ней несовместима, для отката потребуются и предыдущая сборка, и восстановленная копия базы.

## Служба приложения

Создайте системного пользователя и закрытый каталог конфигурации.

```bash
sudo adduser --system --group --no-create-home ancient-game
sudo install -d -m 0700 /etc/ancient-game
sudo touch /etc/ancient-game/ancient-game.env
sudo chmod 0600 /etc/ancient-game/ancient-game.env
sudoedit /etc/ancient-game/ancient-game.env
```

Заполните файл. Для `Jwt__Key` сгенерируйте новый случайный ключ, например `openssl rand -hex 32`. Это отдельный ключ данного VPS. Используйте пароль, заданный для `ancient_demo_app`.

```ini
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_URLS=http://127.0.0.1:5080
AllowedHosts=demo.example.org
ReverseProxy__TrustLoopback=true
RateLimits__AuthRequestsPerMinute=120
DataProtection__KeysPath=/var/lib/ancient-game/keys
ConnectionStrings__DefaultConnection="Host=127.0.0.1;Port=5432;Database=ancient_demo;Username=ancient_demo_app;Password=SET_LOCALLY"
Jwt__Key=SET_A_NEW_RANDOM_SECRET
Jwt__Issuer=AncientGameServer
Jwt__Audience=AncientGameClient
```

Создайте `/etc/systemd/system/ancient-game.service`.

```ini
[Unit]
Description=Ancient Game
After=network.target postgresql.service
Requires=postgresql.service

[Service]
Type=simple
User=ancient-game
Group=ancient-game
WorkingDirectory=/opt/ancient-game/current
ExecStart=/usr/bin/dotnet /opt/ancient-game/current/AncientServer.dll
EnvironmentFile=/etc/ancient-game/ancient-game.env
StateDirectory=ancient-game
StateDirectoryMode=0700
UMask=0077
Restart=on-failure
RestartSec=5
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=strict
ProtectHome=true

[Install]
WantedBy=multi-user.target
```

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now ancient-game
sudo systemctl status ancient-game --no-pager
curl -fsS -H 'Host: demo.example.org' http://127.0.0.1:5080/health
```

Первый запуск создаёт мир в пустой базе, поэтому проверяйте `/health` после завершения запуска. Ключи Data Protection сохраняются при перезапуске и обновлении. Для диагностики используйте `sudo journalctl -u ancient-game -n 100 --no-pager`.

## HTTPS и приёмка

Пример блока в `/etc/caddy/Caddyfile` для прямого подключения пользователей к Caddy. Здесь приложение доверяет заголовкам прокси только от локального Caddy. Перед добавлением CDN или ещё одного прокси обновите список доверенных прокси и повторите проверку ограничения по IP.

```caddyfile
demo.example.org {
    encode zstd gzip
    reverse_proxy 127.0.0.1:5080
}
```

```bash
sudo caddy validate --config /etc/caddy/Caddyfile
sudo systemctl enable --now caddy
sudo systemctl reload caddy
curl -fsS https://demo.example.org/health
curl -fsS -o /dev/null https://demo.example.org/demo/
```

Перед выдачей ссылки участникам проверьте на самом VPS:

1. HTTPS открывается с телефона и компьютера. `/health` отвечает HTTP 200 и `Healthy`.
2. Новый пользователь регистрируется, выбирает персонажа и заселяется. После обновления браузера и перезапуска службы сохраняются персонаж, поселение и прогресс.
3. В двух отдельных аккаунтах пройдите стройку и получение результата, назначьте отряд и завершите поход с боем. Повторите получение награды и убедитесь, что начисление однократное. Проверьте бесплатный подарок и игровые лавки. Оплата рублёвых наборов за реальные деньги в демонстрацию не входит.
4. На отдельной тестовой базе на VPS проведите репетицию с 50 одновременными участниками или синтетическими сессиями. Проверьте вход, карту, состояние поместья, несколько параллельных походов и последующее начисление наград. Зафиксируйте задержки p95, ответы 429/5xx, память процесса и задержку фонового обработчика; при совместном выходе через одну сеть также проверьте вход из-за общего IP.
5. Проверьте восстановление свежей резервной копии на отдельной базе. Ссылка для участников после приёмки — `https://<ваш-домен>/demo/`.

При локальной проверке 50 одновременных регистраций дали p95 16,2 секунды. Для первого показа заранее откройте регистрацию тестовой группе, чтобы участники успели войти до начала. Повторите замеры на выбранном VPS.

Для публичной демоверсии проверьте доступность адреса поддержки, который отдаёт API, и порядок обработки запросов на удаление аккаунта. Возьмите новый ключ JWT для каждого развёртывания. Если запущенный экземпляр использует ключ из прежней конфигурации, которая попадала в историю Git, замените его.
