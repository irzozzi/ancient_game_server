import {
  action,
  art,
  block,
  count,
  el,
  figures,
  heading,
  meter,
  portrait,
  portraits,
  selectOptions,
  toast,
} from "./ui.js?v=6";

const rarities = ["", "Зелёный", "Синий", "Фиолетовый", "Оранжевый", "Красный"];
const frames = { 1: "59987", 2: "0d4d7", 3: "a6802", 5: "4fff9" };
const heroClass = { Воитель: "⚔", Охотник: "➶", Чародей: "✦", Целитель: "✚" };

export function heroes(game, root) {
  root.classList.add("heroes-scene");
  heading(root, "Герои и отряды");
  if (!game.estate) return;
  if (!game.heroes.length) {
    const empty = block(
      root,
      "Соберите первый отряд",
      "Пять героев готовы защищать поселение.",
    );
    action(
      empty,
      "Получить первых героев",
      async () => {
        await game.command("hero-starter");
        await game.open("heroes");
      },
      { className: "gold" },
    );
    return;
  }

  const all = game.heroCatalog.templates;
  const species = (hero) => all.find((entry) => entry.id === hero.templateId);
  const owned = game.heroes;
  const selected =
    owned.find((hero) => hero.id === game.selectedHeroId) ||
    owned.find((hero) => figures[hero.templateId]) ||
    owned[0];
  const template = species(selected);
  const formations = el("section", null, "formation-editor ornate-panel");
  const roster = el("div", null, "roster");
  const commands = el("div", null, "hero-commands");
  const view = el("div", null, "hero-showcase");
  const name = template?.name || selected.templateId;
  const ratio =
    game.estate.heroes.find((hero) => hero.id === selected.id)?.ratio ?? 1;
  const heroInfo = el("div", null, "hero-info");
  const heroName = el("h3", name);
  const frame = frames[template?.rarity];
  if (frame) heroName.prepend(art("assets/" + frame + ".png", "rarity-frame"));
  heroInfo.append(
    el("p", template?.heroClass || "", "accent"),
    heroName,
    el("p", "Ур. " + selected.level + " · " + selected.stars + " ★"),
    meter(ratio, 1, "Здоровье " + Math.floor(ratio * 100) + "%"),
  );
  action(heroInfo, "Развитие", () => statsPanel(game, selected, template), {
    className: "gold",
  });
  view.append(portrait(selected.templateId, name, true), heroInfo);
  for (const hero of owned) {
    const info = species(hero),
      label = info?.name || hero.templateId;
    const tile = action(
      roster,
      "",
      () => {
        game.selectedHeroId = hero.id;
        return game.open("heroes", { reload: false, keepScroll: true });
      },
      { className: "roster-hero" },
    );
    tile.setAttribute("aria-label", label + " · ур. " + hero.level);
    tile.setAttribute("aria-pressed", String(hero.id === selected.id));
    tile.dataset.rarity = info?.rarity || "1";
    tile.append(
      portrait(hero.templateId, label),
      el("span", label),
      el("small", "Ур. " + hero.level),
    );
  }
  action(
    commands,
    "Призвать · " +
      count(game.heroCatalog.provisional.summonPlatinum) +
      " платины",
    async () => {
      const response = await game.command("hero-summon");
      game.selectedHeroId = response.data.heroId;
      await game.open("heroes", { keepScroll: true });
      toast(response.data.duplicate ? "Получены фрагменты" : "Новый герой");
    },
    { className: "gold" },
  );
  action(commands, "Галерея", () => gallery(game), {
    className: "ornate-button",
  });
  root.append(view, roster, commands, formations);
  formation(game, formations, species);
}

function formation(game, root, templateFor) {
  const controls = el("div", null, "formation-controls");
  controls.append(el("h3", "Боевой строй"));
  const select = selectOptions(
    game.squads.map((squad, index) => [squad.id, "Отряд " + (index + 1)]),
    "Отряд",
  );
  if (game.squads.some((squad) => squad.id === game.selectedSquadId))
    select.value = game.selectedSquadId;
  select.onchange = () => {
    game.selectedSquadId = select.value;
    game
      .open("heroes", { reload: false, keepScroll: true })
      .catch((error) => toast(error.message));
  };
  controls.append(select);
  root.append(controls);
  const squad = game.squads.find((entry) => entry.id === select.value);
  if (!squad) {
    root.append(el("p", "Улучшите капище, чтобы открыть отряд."));
    return;
  }
  const first = el("div", null, "squad-row");
  const second = el("div", null, "squad-row reserve");
  for (let position = 1; position <= 5; position++) {
    const member = squad.members.find((entry) => entry.position === position);
    const hero = game.heroes.find((entry) => entry.id === member?.heroId);
    const name = hero
      ? templateFor(hero)?.name || hero.templateId
      : "Добавить героя";
    const slot = action(
      position < 4 ? first : second,
      "",
      () => assign(game, squad, position, hero, templateFor),
      { className: "formation-slot" },
    );
    slot.setAttribute("aria-label", "Позиция " + position + " · " + name);
    if (hero) slot.append(portrait(hero.templateId, name), el("span", name));
    else
      slot.append(
        el("span", "+", "slot-add"),
        el("span", "Позиция " + position),
      );
  }
  root.append(
    el("small", "Первый ряд", "formation-label"),
    first,
    el("small", "Второй ряд", "formation-label"),
    second,
  );
}

function assign(game, squad, position, current, templateFor) {
  const assigned = new Set(
    game.squads.flatMap((entry) =>
      entry.members.map((member) => member.heroId),
    ),
  );
  const available = game.heroes.filter(
    (hero) => !assigned.has(hero.id) || hero.id === current?.id,
  );
  const health = new Map(game.estate.heroes.map((hero) => [hero.id, hero]));
  game.showPanel(
    "Позиция " + position,
    (panel) => {
      const list = el("div", null, "assign-list");
      panel.append(list);
      if (!available.length) list.append(el("p", "Все герои уже в отрядах."));
      for (const hero of available) {
        const name = templateFor(hero)?.name || hero.templateId;
        const status = health.get(hero.id);
        const choice = action(
          list,
          "",
          async () => {
            await game.request("squads/" + squad.id + "/members/" + position, {
              method: "PUT",
              body: { heroId: hero.id },
            });
            await game.open("heroes", { keepScroll: true });
          },
          { className: "hero-choice", disabled: !!status?.healing },
        );
        choice.append(
          portrait(hero.templateId, name),
          el("span", name),
          el("small", "Ур. " + hero.level),
        );
      }
      if (current)
        action(
          panel,
          "Освободить позицию",
          async () => {
            await game.request("squads/" + squad.id + "/members/" + position, {
              method: "DELETE",
            });
            await game.open("heroes", { keepScroll: true });
          },
          { className: "ornate-button" },
        );
    },
    position < 4 ? "Первый ряд" : "Второй ряд",
  );
}

async function statsPanel(game, hero, template) {
  const version = game.version;
  const [stats, development] = await Promise.all([
    game.request("heroes/" + hero.id + "/stats"),
    game.request("heroes/development-wallet"),
  ]);
  if (version !== game.version) return;
  const name = template?.name || hero.templateId;
  const current = game.estate.heroes.find((entry) => entry.id === hero.id);
  const blessing =
    game.estate.inventory.find(
      (entry) => entry.item === "faith-blessing:" + hero.id,
    )?.amount || 0;
  const fragments =
    development.fragments.find((entry) => entry.heroId === hero.id)?.amount ||
    0;
  const update = async (run) => {
    await run();
    await game.open("heroes", { keepPanel: true, keepScroll: true });
    const updated = game.heroes.find((entry) => entry.id === hero.id);
    if (
      updated &&
      document.querySelector("#drawer").open &&
      game.tab === "heroes"
    )
      await statsPanel(game, updated, template);
  };
  game.showPanel(
    name,
    (panel) => {
      const summary = el("div", null, "hero-summary");
      summary.append(portrait(hero.templateId, name));
      const values = el("dl", null, "hero-stats");
      for (const [label, value] of [
        [
          "Здоровье",
          count(stats.currentHealth) + " / " + count(stats.full.health),
        ],
        ["Атака", count(stats.effective.attack)],
        ["Броня", count(stats.effective.armor)],
        ["Скорость", count(stats.effective.attackSpeed)],
        ["Фрагменты", count(fragments)],
        ["Значки", count(development.wallet?.badges)],
      ])
        values.append(el("dt", label), el("dd", value));
      summary.append(values);
      panel.append(summary);
      const buttons = el("div", null, "actions");
      panel.append(buttons);
      action(
        buttons,
        "Повысить уровень",
        () =>
          update(() =>
            game.request("heroes/" + hero.id + "/level-up", {
              method: "POST",
              body: { expectedLevel: hero.level },
            }),
          ),
        {
          className: "gold",
          disabled: hero.level >= game.heroCatalog.maxLevel,
        },
      );
      action(
        buttons,
        "Добавить звезду",
        () =>
          update(() => game.command("hero-star", hero.id, String(hero.stars))),
        {
          disabled:
            hero.stars >= game.heroCatalog.maxStars ||
            fragments <
              hero.stars *
                game.heroCatalog.provisional.starFragmentsPerCurrentStar,
        },
      );
      action(buttons, "Благословение · ур. " + blessing, () =>
        update(() => game.command("faith-bless", hero.id, String(blessing))),
      );
      if (current?.ratio < 1)
        action(
          buttons,
          "Лечить",
          () => update(() => game.command("heal", hero.id)),
          { disabled: current.healing },
        );
    },
    (template?.heroClass || "") +
      " · уровень " +
      hero.level +
      " · " +
      hero.stars +
      " ★",
  );
}

function gallery(game) {
  game.showPanel("Галерея героев", (panel) => {
    const list = el("div", null, "gallery");
    panel.append(list);
    const templates = game.heroCatalog.templates.filter(
      (entry) => figures[entry.id] || portraits[entry.id],
    );
    for (const hero of templates) {
      const panel = el("figure", null, "gallery-hero");
      panel.append(portrait(hero.id, hero.name, true));
      panel.append(
        el(
          "figcaption",
          hero.name +
            " · " +
            (heroClass[hero.heroClass] || "") +
            " " +
            hero.heroClass,
        ),
        el("small", rarities[hero.rarity] || ""),
      );
      list.append(panel);
    }
  });
}
