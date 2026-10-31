#!/usr/bin/env bash
# S12: изолированный PostgreSQL для интеграционных тестов Ancient Game.
#
# Кластер полностью отделён от development/production:
#   - собственный каталог данных .test-pg/ (в .gitignore, не коммитится);
#   - собственный порт (по умолчанию 55432, не 5432 рабочего Postgres.app);
#   - собственный пользователь ancient_test, trust-аутентификация только для loopback;
#   - строка подключения не читается из appsettings и не содержит секретов.
#
# Использование: scripts/test-db.sh <up|down|status|reset|conn|test|purge|help>
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

TEST_PG_ROOT="${TEST_PG_ROOT:-$REPO_ROOT/.test-pg}"
DATA_DIR="$TEST_PG_ROOT/data"
LOG_FILE="$TEST_PG_ROOT/postgres.log"
INIT_LOG="$TEST_PG_ROOT/initdb.log"
PORT="${TEST_PG_PORT:-55432}"
DB_NAME="${TEST_PG_DATABASE:-ancient_game_test}"
DB_USER="${TEST_PG_USER:-ancient_test}"
HOST="127.0.0.1"
SOCKET_DIR="$TEST_PG_ROOT"
DB_COMMENT="Ancient Game isolated integration test database (S12). Never use for development or production."

CONNECTION_STRING="Host=$HOST;Port=$PORT;Database=$DB_NAME;Username=$DB_USER;Application Name=ancient-game-integration-tests;Timeout=5;Command Timeout=30;Pooling=false"

fail() {
  echo "ОШИБКА: $*" >&2
  exit 1
}

require_binaries() {
  local bin
  for bin in initdb pg_ctl psql createdb dropdb pg_isready; do
    command -v "$bin" >/dev/null 2>&1 \
      || fail "не найдена команда '$bin'. Нужен PostgreSQL с утилитами initdb/pg_ctl (например, Postgres.app)."
  done
}

validate_names() {
  [[ "$DB_NAME" =~ ^[a-z0-9_]+$ ]] || fail "TEST_PG_DATABASE должен состоять из строчных латинских букв, цифр и '_'."
  [[ "$DB_NAME" == ancient_game_test* ]] \
    || fail "TEST_PG_DATABASE должен начинаться с 'ancient_game_test' (защита от development/production)."
  [[ "$DB_USER" =~ ^[a-z0-9_]+$ ]] || fail "TEST_PG_USER должен состоять из строчных латинских букв, цифр и '_'."
  [[ "$PORT" =~ ^[0-9]+$ ]] || fail "TEST_PG_PORT должен быть числом."
}

is_running() {
  pg_ctl -D "$DATA_DIR" status >/dev/null 2>&1
}

init_cluster() {
  if [ -d "$DATA_DIR" ]; then
    return
  fi
  mkdir -p "$TEST_PG_ROOT"
  echo "Инициализация изолированного кластера: $DATA_DIR"
  initdb -D "$DATA_DIR" -U "$DB_USER" --auth=trust --encoding=UTF8 --locale=C >"$INIT_LOG" 2>&1 \
    || { tail -20 "$INIT_LOG" >&2; fail "initdb завершился с ошибкой (лог: $INIT_LOG)."; }
}

start_cluster() {
  if is_running; then
    return
  fi
  if pg_isready -h "$HOST" -p "$PORT" >/dev/null 2>&1; then
    fail "порт $PORT уже занят другим сервером PostgreSQL. Задайте другой TEST_PG_PORT."
  fi
  init_cluster
  mkdir -p "$TEST_PG_ROOT"
  pg_ctl -D "$DATA_DIR" -l "$LOG_FILE" \
    -o "-p $PORT -k $SOCKET_DIR -c listen_addresses=$HOST" start >/dev/null \
    || { tail -20 "$LOG_FILE" >&2; fail "кластер не запустился (лог: $LOG_FILE)."; }
  local attempt
  for attempt in $(seq 1 30); do
    if pg_isready -h "$HOST" -p "$PORT" >/dev/null 2>&1; then
      return
    fi
    sleep 0.5
  done
  tail -20 "$LOG_FILE" >&2
  fail "кластер не отвечает на $HOST:$PORT."
}


database_exists() {
  psql -h "$HOST" -p "$PORT" -U "$DB_USER" -d postgres -tAc \
    "SELECT 1 FROM pg_database WHERE datname = '$DB_NAME'" | grep -q 1
}

mark_database() {
  psql -h "$HOST" -p "$PORT" -U "$DB_USER" -d "$DB_NAME" -v ON_ERROR_STOP=1 -q \
    -c "COMMENT ON DATABASE \"$DB_NAME\" IS '$DB_COMMENT'"
}

create_database() {
  if database_exists; then
    return
  fi
  createdb -h "$HOST" -p "$PORT" -U "$DB_USER" "$DB_NAME"
  mark_database
}

up() {
  require_binaries
  validate_names
  start_cluster
  create_database
  echo "Изолированная тестовая БД готова (development/production не затрагиваются)."
  echo "ANCIENT_TEST_DB_CONNECTION=\"$CONNECTION_STRING\""
}

down() {
  require_binaries
  if is_running; then
    pg_ctl -D "$DATA_DIR" stop -m fast >/dev/null
    echo "Тестовый кластер остановлен."
  else
    echo "Тестовый кластер уже остановлен."
  fi
}

status() {
  require_binaries
  if is_running; then
    echo "Кластер: запущен ($DATA_DIR)"
  else
    echo "Кластер: остановлен ($DATA_DIR)"
  fi
  echo "Порт: $PORT, база: $DB_NAME, пользователь: $DB_USER"
  echo "Строка подключения: $CONNECTION_STRING"
  if is_running; then
    if database_exists; then
      echo "База: существует"
      psql -h "$HOST" -p "$PORT" -U "$DB_USER" -d "$DB_NAME" -tAc \
        "SELECT 'Комментарий: ' || COALESCE(shobj_description(oid, 'pg_database'), '(нет)') FROM pg_database WHERE datname = current_database()"
      psql -h "$HOST" -p "$PORT" -U "$DB_USER" -d "$DB_NAME" -tAc \
        "SELECT CASE WHEN to_regclass('public.test_environment_marker') IS NULL THEN 'Маркер тестового контура: нет (схема ещё не создана)' ELSE 'Маркер тестового контура: есть' END"
      psql -h "$HOST" -p "$PORT" -U "$DB_USER" -d "$DB_NAME" -tAc \
        "SELECT 'Players=' || (SELECT count(*) FROM \"Players\") || ', Cities=' || (SELECT count(*) FROM \"Cities\") || ', Continents=' || (SELECT count(*) FROM \"Continents\")" \
        2>/dev/null || echo "Тестовые данные: схема ещё не применена (запустите scripts/test-db.sh test)"
    else
      echo "База: отсутствует"
    fi
  fi
}

reset_db() {
  require_binaries
  validate_names
  start_cluster
  if database_exists; then
    local existing_marker
    existing_marker="$(psql -h "$HOST" -p "$PORT" -U "$DB_USER" -d "$DB_NAME" -tAc "SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = current_database()")"
    [[ "$existing_marker" == "$DB_COMMENT" ]] || fail "отказ reset: база не имеет внешнего маркера тестового контура."
    dropdb -h "$HOST" -p "$PORT" -U "$DB_USER" --force "$DB_NAME"
  fi
  createdb -h "$HOST" -p "$PORT" -U "$DB_USER" "$DB_NAME"
  mark_database
  echo "База $DB_NAME пересоздана. Схема и тестовые данные будут созданы при запуске тестов."
}

conn() {
  validate_names
  echo "$CONNECTION_STRING"
}

run_tests() {
  up >/dev/null
  echo "Запуск тестов с ANCIENT_TEST_DB_CONNECTION (изолированная БД $DB_NAME на $HOST:$PORT)."
  ANCIENT_TEST_DB_CONNECTION="$CONNECTION_STRING" \
    dotnet test "$REPO_ROOT/AncientServer.sln" "$@"
}

purge() {
  require_binaries
  if [ "${1:-}" != "--yes" ]; then
    fail "purge удаляет каталог $TEST_PG_ROOT. Повторите с --yes."
  fi
  case "$TEST_PG_ROOT" in
    "$REPO_ROOT"/.test-pg|"$REPO_ROOT"/.test-pg/*) ;;
    *) fail "отказ: TEST_PG_ROOT='$TEST_PG_ROOT' не является каталогом .test-pg внутри репозитория." ;;
  esac
  if is_running; then
    pg_ctl -D "$DATA_DIR" stop -m fast >/dev/null
  fi
  rm -rf "$TEST_PG_ROOT"
  echo "Тестовый кластер и его данные удалены: $TEST_PG_ROOT"
}

usage() {
  cat <<EOF
S12: изолированная тестовая PostgreSQL для Ancient Game.

Команды:
  up              инициализировать/запустить кластер и создать тестовую БД
  down            остановить кластер (данные сохраняются)
  status          показать состояние, маркер контура и число тестовых строк
  reset           пересоздать тестовую БД (схема и данные появятся при запуске тестов)
  conn            вывести строку подключения для ANCIENT_TEST_DB_CONNECTION
  test [args]     up + dotnet test всего решения с тестовой строкой подключения
  purge --yes     удалить каталог тестового кластера
  help            эта справка

Переменные: TEST_PG_PORT (55432), TEST_PG_DATABASE (ancient_game_test),
TEST_PG_USER (ancient_test), TEST_PG_ROOT (<repo>/.test-pg).

Кластер слушает только 127.0.0.1, аутентификация trust только для loopback.
Рабочие настройки и appsettings не читаются.
EOF
}

case "${1:-help}" in
  up) up ;;
  down) down ;;
  status) status ;;
  reset) reset_db ;;
  conn) conn ;;
  test) shift; run_tests "$@" ;;
  purge) shift; purge "$@" ;;
  help|-h|--help) usage ;;
  *) usage; fail "неизвестная команда '$1'." ;;
esac
