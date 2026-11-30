import {
  action,
  art,
  block,
  clock,
  count,
  el,
  heading,
  gameIcon,
  meter,
  names,
  selectOptions,
  toast,
} from "./ui.js?v=8";

const rooms = [
  { kind: "kapishche", x: 608, y: 49 },
  { kind: "guild-hall", x: 913, y: 49 },
  { kind: "forge", x: 243, y: 520 },
  {
    kind: "shard-workshop",
    species: "ordinary",
    label: "Обычные осколки",
    file: "dc028",
    x: 506,
    y: 520,
  },
  {
    kind: "shard-workshop",
    species: "myth",
    label: "Мифические осколки",
    file: "31cef",
    x: 769,
    y: 520,
  },
  {
    kind: "shard-workshop",
    species: "divine",
    label: "Божественные осколки",
    file: "41dd3",
    x: 1032,
    y: 520,
  },
  { kind: "hospital", file: "40576", x: 237, y: 975 },
  { kind: "platinum-workshop", file: "2fe1f", x: 502, y: 975 },
  { kind: "spirit-workshop", file: "7fb87", x: 767, y: 975 },
  { kind: "storage", file: "0de3b", x: 1032, y: 975 },
  { kind: "garrison", x: 778, y: 1456 },
];
const slots = {
  head: "Шлем",
  chest: "Доспех",
  shoulders: "Наплечники",
  legs: "Поножи",
  feet: "Обувь",
  hands: "Перчатки",
  ring: "Кольцо",
  amulet: "Амулет",
  weapon: "Оружие",
};
const boosterDurations = [
  ["1m", "1 мин."],
  ["5m", "5 мин."],
  ["15m", "15 мин."],
  ["30m", "30 мин."],
  ["1h", "1 ч"],
  ["2h", "2 ч"],
  ["8h", "8 ч"],
  ["1d", "1 день"],
  ["3d", "3 дня"],
  ["7d", "7 дней"],
];
const roomFor = (game, kind) =>
  game.estate.rooms.find((room) => room.kind === kind);
const labelFor = (spec) => spec.label || names[spec.kind];
const roomLevelLabel = (room) =>
  room ? "Уровень " + room.level : "Свободная комната";
const workNames = {
  build: "Строительство",
  heal: "Лечение",
  shards: "Производство осколков",
};
const claimedLabels = {
  build: "Постройка принята. Строитель свободен.",
  heal: "Лечение завершено.",
  shards: "Осколки получены.",
};
const operationViews = new WeakMap();
const operationLabel = (operation) =>
  workNames[operation.kind] +
  " · " +
  (names[operation.roomKind] || operation.roomKind);

function roomImage(spec, room) {
  const file =
    spec.kind === "storage" && room?.level > 1 ? "168f4" : spec.file || "d7995";
  return "assets/" + file + ".webp";
}

function requirements(definition) {
  const capital =
    definition.kind === "kapishche"
      ? definition.unlock
      : Math.max(definition.unlock, definition.level);
  const needed = definition.requirements.filter(
    (entry) => entry.kind !== "kapishche",
  );
  const explicitCapital =
    definition.requirements.find((entry) => entry.kind === "kapishche")
      ?.level ?? 0;
  return [
    ...needed,
    { kind: "kapishche", level: Math.max(explicitCapital, capital) },
  ];
}

export function roomNextStep(game, kind, level, visited = new Set()) {
  const current = roomFor(game, kind)?.level ?? 0;
  if (current >= level || visited.has(kind)) return kind;
  visited.add(kind);
  const next = game.estateCatalog.content.buildings.find(
    (entry) => entry.kind === kind && entry.level === current + 1,
  );
  const missing =
    next &&
    requirements(next).find(
      (entry) => (roomFor(game, entry.kind)?.level ?? 0) < entry.level,
    );
  return missing
    ? roomNextStep(game, missing.kind, missing.level, visited)
    : kind;
}

export async function goToRoom(game, kind) {
  await game.open("estate");
  const spec = rooms.find((entry) => entry.kind === kind);
  if (spec && game.tab === "estate") showRoom(game, spec);
}

const roomTips = {
  kapishche:
    "Уровень капища ограничивает уровни комнат и развитие героев. На определённых уровнях открываются новые комнаты и отряды.",
  "platinum-workshop":
    "Собирайте платину для строительства и улучшения комнат.",
  "spirit-workshop":
    "Здесь накапливается энергия духа для героев, цехов и лечения.",
  storage:
    "Увеличивает буфер каждой мастерской. Как только буфер заполнен, производство ждёт сбора.",
  "shard-workshop":
    "Заказывайте осколки для развития героев. Повышайте уровень цеха, чтобы открыть следующие ступени.",
  "guild-hall": "Позволяет основать гильдию или вступить в существующую.",
  hospital:
    "Лечит раненых до полного здоровья. После лечения снова назначьте героя в отряд.",
  forge: "Здесь можно делать и улучшать экипировку героев.",
  garrison: "Здесь открываются возможности защиты города отрядами.",
};

export function estate(game, root) {
  root.classList.add("estate-scene");
  if (!game.estate) {
    heading(root, "Поселение", "Сначала выберите город.");
    action(root, "Открыть карту", () => game.open("map"), {
      className: "gold",
    });
    return;
  }
  const head = heading(
    root,
    "Поселение",
    "Капище · ур. " + roomFor(game, "kapishche").level,
  );
  const shortcuts = el("div", null, "estate-shortcuts");
  const store = action(shortcuts, "Магазин", () => game.open("market"));
  store.prepend(art("assets/2e37a.png", "button-icon"));
  const bag = action(shortcuts, "Схрон", () => game.open("stash"));
  bag.prepend(art("assets/635b5.png", "button-icon"));
  head.append(shortcuts);
  const level = roomFor(game, "kapishche").level;
  const nextCapital = game.estateCatalog.content.buildings.some(
    (entry) => entry.kind === "kapishche" && entry.level === level + 1,
  );
  if (nextCapital) {
    const next = roomNextStep(game, "kapishche", level + 1);
    const hint = el("div", null, "estate-hint");
    const construction = game.estate.operations.find(
      (operation) => operation.kind === "build",
    );
    const target = construction?.roomKind ?? next;
    const words = construction
      ? (construction.status === "ready" ? "Заберите " : "Строится ") +
        (names[target] ?? target).toLowerCase()
      : next === "kapishche"
        ? "Готово к улучшению капища"
        : "Следующий шаг · " + names[next];
    hint.append(gameIcon("ledger"), el("strong", words));
    action(
      hint,
      "Открыть",
      () =>
        showRoom(
          game,
          rooms.find((entry) => entry.kind === target),
        ),
      { className: "gold" },
    );
    action(hint, "Задания", () => game.open("guide"));
    root.append(hint);
  }

  const landscape = el("div", null, "estate-building");
  landscape.append(art("assets/settlement.webp", "estate-art"));
  root.append(landscape);
  for (const spec of rooms) {
    const room = roomFor(game, spec.kind);
    const label = labelFor(spec);
    const selected = action(landscape, "", () => showRoom(game, spec), {
      className: "estate-room",
    });
    selected.setAttribute("aria-label", label);
    selected.style.setProperty("--room-x", (40 + spec.x) / 14.4 + "%");
    selected.style.setProperty("--room-y", (266 + spec.y - 307) / 22.4 + "%");
    selected.classList.toggle("furnished", !!room);
    selected.append(art(roomImage(spec, room), "room-picture"));
    if (!room) selected.append(art("assets/48295.webp", "room-cover"));
    if (!room) {
      const lock = el("span", null, "room-lock");
      lock.append(art("assets/f9675.png"));
      selected.append(lock);
    }
    const text = el("span", null, "room-caption");
    text.append(
      el("strong", label),
      el("small", room ? "Ур. " + room.level : "Построить"),
    );
    selected.append(text);
    const work = game.estate.operations.find(
      (operation) =>
        operation.roomKind === spec.kind &&
        (operation.kind !== "shards" ||
          operation.snapshot.shardKind === spec.species),
    );
    if (work) {
      selected.classList.add(
        work.status === "ready" ? "ready-room" : "working-room",
      );
      const state = el(
        "span",
        work.status === "ready" ? "Готово" : "",
        "room-work",
      );
      if (work.status === "running") state.dataset.deadline = work.readyAtUtc;
      selected.append(state);
    }
  }

  const tasks = el("div", null, "estate-queue");
  for (const work of game.estate.operations) {
    const chip = action(tasks, "", () => showOperation(game, work), {
      className: "operation-chip",
    });
    chip.append(el("strong", operationLabel(work)));
    const timer = el("small", work.status === "ready" ? "Можно забрать" : "");
    if (work.status === "running") timer.dataset.deadline = work.readyAtUtc;
    chip.append(timer);
  }
  root.append(tasks);
  const gameTimeAtRender = Date.parse(game.estate.now);
  const renderStarted = performance.now();
  let updating = false;
  function tick() {
    const gameTime = gameTimeAtRender + performance.now() - renderStarted;
    let finished = false;
    for (const item of root.querySelectorAll("[data-deadline]")) {
      const seconds = (Date.parse(item.dataset.deadline) - gameTime) / 1000;
      item.textContent = clock(seconds);
      if (seconds <= 0) finished = true;
    }
    if (finished && root.isConnected && !updating) {
      updating = true;
      return game
        .open("estate", { keepPanel: true, keepScroll: true })
        .then((rendered) => {
          if (!rendered || game.tab !== "estate") return;
          const drawer = document.querySelector("#drawer[open]");
          if (!drawer) return;
          const level = drawer.querySelector("[data-estate-room]");
          if (level) {
            const text = roomLevelLabel(
              roomFor(game, level.dataset.estateRoom),
            );
            if (text !== level.textContent) level.textContent = text;
          }
          for (const entry of drawer.querySelectorAll(
            "[data-estate-operation]",
          )) {
            const operation = game.estate.operations.find(
              (item) => item.id === entry.dataset.estateOperation,
            );
            operationViews.get(entry)(operation);
          }
        })
        .finally(() => {
          updating = false;
        });
    }
  }
  tick();
  return tick;
}

async function updateEstate(game, send, redraw) {
  const owner = game.owner;
  const drawer = document.querySelector("#drawer");
  const title = drawer.querySelector("#drawer-title");
  await send();
  if (game.owner !== owner || game.tab !== "estate") return;

  const rendered = await game.open("estate", {
    keepPanel: true,
    keepScroll: true,
  });
  if (rendered && drawer.open && title?.isConnected) redraw?.();
}

function finishInRoom(game, spec, command, target = "", value = "", message) {
  return updateEstate(
    game,
    () => game.command(command, target, value),
    () => {
      showRoom(game, spec, { keepScroll: true });
      if (message) toast(message);
    },
  );
}

function showRoom(game, spec, { keepScroll = false, claimed } = {}) {
  const room = roomFor(game, spec.kind);
  const level = room?.level || 0;
  const next = game.estateCatalog.content.buildings.find(
    (entry) => entry.kind === spec.kind && entry.level === level + 1,
  );
  const active = game.estate.operations.filter(
    (entry) => entry.roomKind === spec.kind,
  );
  const construction = game.estate.operations.find(
    (entry) => entry.kind === "build",
  );
  const command = (...args) => finishInRoom(game, spec, ...args);
  const render = (panel) => {
    const plaque = el("p", roomLevelLabel(room), "room-plaque");
    plaque.dataset.estateRoom = spec.kind;
    panel.append(
      art(roomImage(spec, room), "room-feature"),
      plaque,
      el("p", roomTips[spec.kind], "room-tip"),
    );
    if (claimed)
      block(panel, operationLabel(claimed), claimedLabels[claimed.kind]);
    for (const operation of active.filter(
      (entry) =>
        entry.kind !== "shards" || entry.snapshot.shardKind === spec.species,
    )) {
      const entry = block(panel, operationLabel(operation));
      showOperationControls(game, entry, spec, operation, () =>
        showRoom(game, spec, { keepScroll: true, claimed: operation }),
      );
    }
    if (next) {
      const missing = requirements(next).filter(
        (entry) => (roomFor(game, entry.kind)?.level ?? 0) < entry.level,
      );
      const title = level
        ? "Улучшение до уровня " + next.level
        : "Открыть комнату";
      const build = block(panel, title);
      build.append(
        el(
          "p",
          "Базовая цена " +
            count(next.platinum) +
            " платины · время " +
            clock(next.seconds),
        ),
      );
      if (spec.kind === "kapishche") {
        const limits = game.estateCatalog.extras.levels.find(
          (entry) => entry.level === next.level,
        );
        const unlocks = game.estateCatalog.content.buildings
          .filter((entry) => entry.level === 1 && entry.unlock === next.level)
          .map((entry) => names[entry.kind])
          .filter(Boolean);
        build.append(
          el(
            "p",
            "После улучшения комнаты можно поднимать до ур. " +
              next.level +
              ".",
          ),
        );
        if (limits)
          build.append(
            el(
              "p",
              "Лимит героя " +
                limits.heroLevelLimit +
                " · отрядов " +
                limits.squads,
              "muted",
            ),
          );
        if (unlocks.length)
          build.append(el("p", "Откроются " + unlocks.join(", "), "accent"));
      }
      if (missing.length) {
        const list = el("ul", null, "requirement-list");
        for (const entry of missing) {
          const row = el("li");
          row.append(
            el("span", names[entry.kind] + " · нужен ур. " + entry.level),
          );
          const nextKind = roomNextStep(game, entry.kind, entry.level);
          if (nextKind !== spec.kind)
            action(row, "Перейти", () =>
              showRoom(
                game,
                rooms.find((candidate) => candidate.kind === nextKind),
              ),
            );
          list.append(row);
        }
        build.append(list);
      }
      if (construction && construction.roomKind !== spec.kind)
        build.append(el("p", "Строитель занят", "muted"));
      action(
        build,
        level ? "Улучшить" : "Построить",
        () => command("build", spec.kind),
        { className: "gold", disabled: !!construction || !!missing.length },
      );
    }
    if (!room) return;
    const production = game.estate.production.find(
      (entry) => entry.roomId === room.id,
    );
    if (production) {
      const entry = block(
        panel,
        "Производство",
        count(Math.floor(production.buffer)) +
          " / " +
          count(production.bufferCapacity) +
          " в запасе · " +
          count(production.perHour) +
          " в час",
      );
      entry.append(
        meter(production.buffer, production.bufferCapacity, "Запас комнаты"),
      );
      action(entry, "Собрать", () => command("production-claim", room.id), {
        className: "gold",
        disabled: production.buffer < 1,
      });
    }
    if (spec.species)
      showShardControls(game, panel, room, spec.species, command);
    if (spec.kind === "forge") showForgeControls(game, panel, command);
    if (spec.kind === "hospital") {
      const wounded = game.estate.heroes.filter(
        (entry) => entry.ratio < 1 && !entry.healing,
      );
      if (!wounded.length) block(panel, "Герои здоровы");
      for (const entry of wounded) {
        const hero = game.heroes.find((item) => item.id === entry.id);
        const name = heroName(game, hero);
        const patient = block(
          panel,
          name,
          Math.floor(entry.ratio * 100) + "% здоровья",
        );
        action(patient, "Начать лечение", () => command("heal", entry.id), {
          className: "gold",
        });
      }
    }
    if (spec.kind === "kapishche") {
      const faith = game.estate.faith;
      const section = block(
        panel,
        "Вера",
        count(faith?.followers) +
          " последователей · " +
          count(Math.floor(faith?.buffer ?? 0)) +
          " ожидает",
      );
      section
        .querySelector("h3")
        .prepend(art("assets/63863.png", "button-icon"));
      action(section, "Собрать веру", () => command("faith-claim"), {
        disabled: (faith?.buffer ?? 0) < 1,
        className: "gold",
      });
    }
    if (spec.kind === "guild-hall")
      action(panel, "Открыть гильдию", () => game.open("guild"), {
        className: "gold",
      });
    if (spec.kind === "garrison")
      action(panel, "Перейти к карте", () => game.open("map"), {
        className: "gold",
      });
    if (spec.kind === "storage")
      action(panel, "Посмотреть запасы", () => game.open("stash"), {
        className: "gold",
      });
  };
  game.showPanel(labelFor(spec), render, "", { keepScroll });
}

function showShardControls(game, panel, room, species, command) {
  const source =
    species === "ordinary"
      ? game.estateCatalog.extras.recipes
      : game.estateCatalog.extras.specialRecipes;
  const recipes = source.filter(
    (recipe) => recipe.level === room.level && room.level >= recipe.unlock,
  );
  const view = block(panel, "Осколки");
  const tier = selectOptions(
    recipes.map((recipe) => [String(recipe.tier), "Ступень " + recipe.tier]),
    "Ступень осколков",
  );
  const currency = selectOptions(
    [
      ["spirit", "Дух"],
      ["donation", "Златники"],
    ],
    "Валюта",
  );
  const info = el("p", null, "muted");
  view.append(tier);
  if (species !== "ordinary") view.append(currency);
  view.append(info);
  function cost() {
    const recipe = recipes.find((entry) => String(entry.tier) === tier.value);
    info.textContent = recipe
      ? count(recipe.amount) +
        " шт. · " +
        count(recipe[currency.value]) +
        " " +
        (currency.value === "spirit" ? "духа" : "златников") +
        " · " +
        clock(recipe.seconds)
      : "Повысьте уровень мастерской.";
  }
  tier.onchange = currency.onchange = cost;
  cost();
  action(
    view,
    "Запустить производство",
    () =>
      command(
        "shards",
        room.id,
        species === "ordinary"
          ? tier.value
          : [species, tier.value, currency.value].join(":"),
      ),
    {
      className: "gold",
      disabled:
        !recipes.length ||
        game.estate.operations.some(
          (entry) => entry.kind === "shards" && entry.targetId === room.id,
        ),
    },
  );
}

export function heroName(game, hero) {
  return hero
    ? game.heroCatalog.templates.find((entry) => entry.id === hero.templateId)
        ?.name || hero.templateId
    : "Герой";
}

function showForgeControls(game, panel, command) {
  const forge = block(
    panel,
    "Создать снаряжение",
    count(game.heroCatalog.provisional.forgePlatinumPerLevel) +
      " платины · " +
      count(game.heroCatalog.provisional.forgeSpiritPerLevel) +
      " духа",
  );
  const slot = selectOptions(Object.entries(slots), "Снаряжение");
  forge.append(slot);
  action(
    forge,
    "Выковать",
    () => command("forge-craft", "", slot.value, "Предмет выкован"),
    { className: "gold" },
  );
  for (const item of game.estate.equipment) {
    const view = block(
      panel,
      slots[item.slot] + " · ур. " + item.level,
      "+" +
        item.attack +
        " атаки · +" +
        item.health +
        " HP · +" +
        item.armor +
        " брони",
    );
    const wear = selectOptions(
      [
        ["", "В запасах"],
        ...game.heroes.map((hero) => [hero.id, heroName(game, hero)]),
      ],
      "Владелец " + slots[item.slot],
    );
    wear.value = item.heroId || "";
    const controls = el("div", null, "actions");
    view.append(wear, controls);
    action(
      controls,
      "Назначить",
      () => command("equipment-equip", item.id, wear.value),
      { className: "gold" },
    );
    action(
      controls,
      "Усилить",
      () => command("forge-upgrade", item.id, String(item.level)),
      { disabled: item.level >= roomFor(game, "forge").level },
    );
  }
}

function showOperation(game, operation) {
  const spec = rooms.find(
    (entry) =>
      entry.kind === operation.roomKind &&
      (operation.kind !== "shards" ||
        entry.species === operation.snapshot.shardKind),
  );
  game.showPanel(operationLabel(operation), (panel) => {
    showOperationControls(game, panel, spec, operation);
  });
}

function showOperationControls(game, parent, spec, operation, redraw) {
  const entry = el("div");
  entry.dataset.estateOperation = operation.id;
  const status = el("p");
  status.setAttribute("role", "status");
  entry.append(status);

  let current;
  const button = action(entry, "", () => {
    if (current.status !== "ready") return showBooster(game, current, spec);
    return updateEstate(
      game,
      async () => {
        try {
          await game.command("claim", current.id);
        } catch (error) {
          if (error.message !== "ALREADY_CLAIMED") throw error;
        }
        render({ ...current, status: "claimed" });
      },
      redraw,
    );
  });
  function render(next) {
    const previous = current;
    current = next ?? { ...previous, status: "claimed" };
    if (
      previous?.status === current.status &&
      previous.readyAtUtc === current.readyAtUtc
    )
      return;

    if (current.status === "claimed") {
      status.textContent = claimedLabels[current.kind];
      button.hidden = true;
    } else if (current.status === "ready") {
      status.textContent = "Готово";
      button.textContent = "Забрать";
      button.className = "gold";
    } else {
      status.textContent =
        "До " + new Date(current.readyAtUtc).toLocaleTimeString("ru-RU");
      button.textContent = "Ускорить";
      button.className = "ornate-button";
    }
  }
  operationViews.set(entry, render);
  render(operation);
  parent.append(entry);
}

function showBooster(game, operation, spec) {
  game.showPanel(
    "Ускорить",
    (panel) => {
      const owned = boosterDurations.filter(([key]) =>
        game.estate.inventory.some(
          (entry) => entry.item === "booster-" + key && entry.amount > 0,
        ),
      );
      if (!owned.length) {
        block(panel, "Ускорителей нет");
        action(
          panel,
          "Открыть лавку",
          () => {
            game.marketCategory = "boost";
            return game.open("exchange");
          },
          {
            className: "gold",
          },
        );
        return;
      }
      const duration = selectOptions(owned, "Ускоритель");
      panel.append(duration);
      action(
        panel,
        "Применить",
        () => finishInRoom(game, spec, "boost", operation.id, duration.value),
        { className: "gold" },
      );
    },
    operationLabel(operation),
  );
}
