> Исторический документ завершённого E. Не использовать как активную очередь или список неотвеченных вопросов. Текущий вход: [ROADMAP-CURRENT.md](ROADMAP-CURRENT.md); новый опросник находится в папке ai-memory/planning.

> Обновление 20.11.2026: блок E реализуется Codex по принятым решениям и разрешённому временному балансу. Перед любым новым запуском прочитать актуальный E-RUNTIME-20261120.md / docs/STAGE5-E-RUNTIME.md и итоговое ревью. Исторические блокировки U ниже не означают отсутствие новых решений. Не перезапускать уже выполненные карточки.

# Этап E запуск Cline от 6 ноября 2026

Сначала E01. Один новый чат на одну строку ниже; handoff после каждого. Codex проверяет весь накопленный пакет и делает локальный коммит после исправлений, push не выполнять. Начальный код 2e7969a, не обещание текущего числа тестов: проверять status и запускать нужные проверки.

## Порядок
1. [tasks/E01.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E01.md) — Контракт времени команд и жизненного цикла очередей.
2. [tasks/E02-01.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E02-01.md) — Проверенный каталог одного строительного шага.
3. [tasks/E02-02.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E02-02.md) — Экземпляры комнат и общий строительный слот.
4. [tasks/E02-03.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E02-03.md) — Однократное создание стартового поместья.
5. [tasks/E03.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E03.md) — Старт одного реального улучшения комнаты.
6. [tasks/E04.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E04.md) — Готовность и получение одной стройки.
7. [tasks/E04-01.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E04-01.md) — Один универсальный ускоритель для стройки.
8. [tasks/E05-01.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E05-01.md) — Накопление одного непрерывного ресурса.
9. [tasks/E05-02.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E05-02.md) — Сбор произведённой платины в Хранилище.
10. [tasks/E05-03.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E05-03.md) — Одна партия обычных осколков первого тира.
11. [tasks/E06-01.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E06-01.md) — Единое состояние героя для лечения и боя.
12. [tasks/E06-02.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E06-02.md) — Запуск лечения одного героя.
13. [tasks/E06-03.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E06-03.md) — Получение вылеченного героя и освобождение слота.
14. [tasks/E07-01.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E07-01.md) — Домен очковых исследований гильдии.
15. [tasks/E07-02.md](/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E07-02.md) — Один реальный взнос в исследование гильдии.

E07-01 (чистый домен) можно выполнить независимо после E01. E07-02 ждёт настоящих G02/G03 и U7; не запускать G-модуль без отдельного поручения. Остальные U блокируют только указанные зависимые проходы. Не считать группу завершённой, если часть обязательных U ещё открыта.

## Текст первого задания

Прочитай `/Users/yarul/projects/ancient_game/ai-memory/backend-roadmap/tasks/E01.md` и необходимые разделы `/Users/yarul/projects/ancient_game/ai-memory/planning/E-OWNER-DECISIONS-20261106.md`. Выполни только E01: контракт времени, команд и очередей. Игровые ответы уже разобраны, не повторяй весь опросник. Не реализуй другие E, не меняй Unity, не делай commit/push и не трогай рабочую БД. Сохрани E01-HANDOFF.md и остановись. Если остаётся игровая развилка — предложи варианты на понятном языке, техническое решение выбери самостоятельно в пределах карточки.

## Что передавать следующему чату

Карточку следующей задачи и handoff её непосредственных зависимостей. Дословный Word нужен только при противоречии: не загружать его целиком каждый раз. Изменения Codex C не откатывать. ВопросыU1–U8 собирать один раз по общему файлу; решения записывать с датой, рекомендация не равна утверждению.
