import {
  action,
  art,
  block,
  count,
  el,
  heading,
  selectOptions,
  toast,
} from "./ui.js?v=6";

const themes = {
  earth: "Земля",
  wind: "Ветер",
  fire: "Огонь",
  water: "Вода",
  void: "Центр мира",
};
const cityTargets = {
  camp: { label: "Лагеря", icon: "⚔", action: "Напасть" },
  dungeon: {
    label: "Подземелья",
    icon: "assets/1cefa.png",
    action: "Отправить в подземелье",
  },
  mine: { label: "Шахты", icon: "assets/97f1c.png", action: "Начать добычу" },
};
const camps = {
  goblin: "Гоблины",
  wolf: "Волки",
  skeleton: "Скелеты",
  bandit: "Разбойники",
};
const dungeons = {
  ancient_temple: "Древний храм",
  cursed_crypt: "Проклятый склеп",
  dragon_lair: "Логово дракона",
};
const angle = (x, z) => (Math.atan2(z, x) + 2 * Math.PI) % (2 * Math.PI);
const hexWidth = Math.sqrt(3);

function ring(radius) {
  const result = [];
  for (let q = -radius; q <= radius; q++) {
    for (let r = -radius; r <= radius; r++) {
      if (Math.max(Math.abs(q), Math.abs(r), Math.abs(q + r)) !== radius)
        continue;
      result.push({ x: hexWidth * (q + r / 2), y: 1.5 * r });
    }
  }
  return result.sort((a, b) => angle(a.x, a.y) - angle(b.x, b.y));
}

export async function world(game, root) {
  const continents = (
    await game.request(
      "game/continents?playerId=" + encodeURIComponent(game.owner),
    )
  ).sort((a, b) => a.id - b.id);
  const continent =
    continents.find(
      (c) => c.id === (game.continentId ?? game.player.continentId),
    ) ??
    continents.find((c) => c.canSpawn) ??
    continents[0];
  if (!continent) {
    heading(root, "Карта недоступна");
    return;
  }
  game.continentId = continent.id;
  const settling = !game.player.cityId;
  const cities = await game.request("game/cities?continentId=" + continent.id);
  root.classList.add("world-scene");
  root.dataset.element = continent.element;
  const toolbar = el("div", null, "world-toolbar");
  const title = heading(
    toolbar,
    continent.name,
    settling
      ? "Выберите свободную соту I уровня"
      : "Выберите город, чтобы открыть его земли",
  );
  const choose = action(
    title,
    "Континенты",
    () => showContinents(game, continents, continent),
    { className: "ornate-button" },
  );
  choose.prepend(art("assets/18686.png", "button-icon"));
  root.append(toolbar);

  const scroll = el("div", null, "map-scroll");
  scroll.tabIndex = 0;
  scroll.setAttribute("aria-label", "Карта городов");
  const board = el("div", null, "hex-board");
  board.classList.toggle("makosh", continent.id === 1);
  scroll.append(board);
  root.append(scroll);

  // The five server rings (36 / 30 / 24 / 18 / 12) match axial hex radii 6 to 2.
  // Within a ring use the server azimuth, so cities retain their neighbors.
  const width = hexWidth * 13 + 0.65,
    height = 20.65;
  const levels = ["", "I", "II", "III", "IV", "V"];
  const canSettle = (city) => continent.canSpawn && city.canSettle;
  for (const level of [1, 2, 3, 4, 5]) {
    const tiles = ring(7 - level);
    const citiesAtLevel = cities
      .filter((c) => c.level === level)
      .sort(
        (a, b) =>
          angle(a.centerX, a.centerZ) - angle(b.centerX, b.centerZ) ||
          a.id - b.id,
      );
    citiesAtLevel.forEach((city, index) => {
      const tile = tiles[index];
      if (!tile) return;
      const home = city.id === game.player.cityId;
      const enabled = settling ? canSettle(city) : !continent.isLocked;
      const tooltip =
        (city.name || "Город " + city.id) +
        " · " +
        levels[city.level] +
        " уровень" +
        (home ? " · Ваше поселение" : "") +
        (settling
          ? enabled
            ? " · " +
              (city.capacity - city.settlementsCount) +
              " свободных мест"
            : " · Заселение закрыто"
          : "");
      const cell = action(board, "", () => cityPanel(game, continent, city), {
        className: "hex-city",
        disabled: !enabled,
      });
      cell.setAttribute("aria-label", tooltip);
      cell.title = tooltip;
      cell.dataset.level = city.level;
      cell.classList.toggle("settle", settling && enabled);
      cell.classList.toggle("home-city", home);
      cell.style.setProperty("--x", 50 + (tile.x / width) * 100 + "%");
      cell.style.setProperty("--y", 50 + (tile.y / height) * 100 + "%");
      if (home) cell.append(art("assets/626e7.png", "home-marker"));
      else cell.append(el("span", levels[city.level]));
    });
  }

  const center = el("div", null, "map-center");
  center.append(
    art("assets/18686.png"),
    el("span", themes[continent.element] || continent.name),
  );
  board.append(center);

  const tools = el("div", null, "map-tools");
  const scale = (expanded) => {
    const centerX =
      (scroll.scrollLeft + scroll.clientWidth / 2) / scroll.scrollWidth;
    board.classList.toggle("zoomed", expanded);
    scroll.scrollLeft = centerX * scroll.scrollWidth - scroll.clientWidth / 2;
    zoom.setAttribute("aria-pressed", String(expanded));
  };
  const zoom = action(tools, "Увеличить", () => {
    const expanded = !board.classList.contains("zoomed");
    scale(expanded);
    zoom.textContent = expanded ? "Уменьшить" : "Увеличить";
  });
  zoom.setAttribute("aria-pressed", "false");

  if (settling) {
    const places = cities
      .filter(canSettle)
      .sort((a, b) => (a.name || "").localeCompare(b.name || "", "ru"));
    const choices = selectOptions(
      [
        ["", "Свободные города I уровня"],
        ...places.map((c) => [String(c.id), c.name || "Город " + c.id]),
      ],
      "Свободные города первого уровня",
    );
    choices.disabled = !places.length;
    choices.onchange = () => {
      const city = places.find((c) => String(c.id) === choices.value);
      if (city)
        cityPanel(game, continent, city).catch((error) => toast(error.message));
      choices.value = "";
    };
    tools.append(choices);
    root.append(
      el(
        "p",
        places.length
          ? places.length + " городов для заселения"
          : "Здесь пока нет свободных городов",
        "map-availability",
      ),
    );
  }
  root.append(tools);
}

function showContinents(game, continents, current) {
  game.showPanel("Континенты", (panel) => {
    const list = el("div", null, "continents");
    panel.append(list);
    for (const continent of continents) {
      const locked = continent.isLocked;
      const full = !continent.canSpawn && !locked;
      const unavailable = locked || (!game.player.cityId && full);
      const button = action(
        list,
        "",
        async () => {
          game.continentId = continent.id;
          game.closePanel();
          await game.open("map", { reload: false });
        },
        { className: "continent-choice", disabled: unavailable },
      );
      button.dataset.element = continent.element;
      button.classList.toggle("current", continent.id === current.id);
      if (unavailable) button.append(art("assets/cd164.png", "continent-lock"));
      button.append(
        el("strong", continent.name),
        el("span", themes[continent.element] || continent.description),
      );
      button.append(
        el(
          "small",
          locked
            ? "Закрыт" +
                (continent.levelRequirement > 1
                  ? " · от ур. " + continent.levelRequirement
                  : "")
            : full
              ? "Заполнен"
              : continent.players + " жителей",
        ),
      );
    }
  });
}

async function cityPanel(game, continent, city) {
  if (!game.player.cityId && (!city.canSettle || !continent.canSpawn)) return;
  const version = game.version;
  const data = await game.request("game/cities/" + city.id);
  if (game.version !== version) return;
  const vacant = data.capacity - data.settlements.length;
  if (!game.player.cityId) {
    game.showPanel(
      data.name || "Город " + data.id,
      (panel) => {
        panel.append(art("assets/18686.png", "city-emblem"));
        if (data.buff) panel.append(el("p", data.buff, "city-bonus"));
        action(
          panel,
          "Основать поселение",
          async () => {
            await game.request("game/spawn", {
              method: "POST",
              body: { continentId: continent.id, cityId: data.id },
            });
            await game.open("estate");
          },
          {
            className: "gold primary",
            disabled: data.level !== 1 || vacant <= 0 || !continent.canSpawn,
          },
        );
      },
      "I уровень · " + Math.max(0, vacant) + " свободных мест",
    );
    return;
  }

  game.showPanel(
    data.name || "Город " + data.id,
    (panel) => {
      if (data.buff) panel.append(el("p", data.buff, "city-bonus"));
      const squads = game.squads.map((squad, i) => [
        squad.id,
        "Отряд " + (i + 1) + " · " + squad.members.length + "/5",
      ]);
      const squad = selectOptions(squads, "Отряд");
      const eligible = () =>
        game.squads.find((entry) => entry.id === squad.value)?.members.length >
        0;
      const send = async (kind, targetId) => {
        if (!eligible()) throw new Error("EMPTY_SQUAD");
        await game.march(squad.value, data.id, kind, String(targetId));
        await game.open("marches");
      };

      panel.append(squad);
      const filters = el("div", null, "actions city-filters");
      const site = el("div", null, "city-terrain");
      const selected = el("div", null, "target-picked");
      panel.append(filters, site, selected);
      const byKind = {
        camp: data.mobCamps,
        dungeon: data.dungeons,
        mine: data.mines,
      };
      function target(kind, item) {
        const name =
          kind === "camp"
            ? (camps[item.mobType] || item.mobType) + " · ур. " + item.level
            : kind === "dungeon"
              ? dungeons[item.dungeonType] || item.dungeonType
              : item.type === "spirit"
                ? "Шахта духа"
                : "Шахта платины";
        const available =
          kind === "camp"
            ? item.isAlive
            : kind === "dungeon"
              ? item.isAvailable
              : item.amount > 0;
        return { name, available };
      }
      function pick(kind, item) {
        const { name, available } = target(kind, item);
        selected.replaceChildren();
        const info = block(
          selected,
          name,
          kind === "mine"
            ? count(item.amount) + " / " + count(item.maxAmount)
            : !available
              ? "Цель восстанавливается"
              : "",
        );
        action(info, cityTargets[kind].action, () => send(kind, item.id), {
          className: "gold",
          disabled: !available,
        });
      }
      function show(kind) {
        for (const button of filters.children)
          button.setAttribute(
            "aria-pressed",
            String(button.dataset.kind === kind),
          );
        site.replaceChildren();
        selected.replaceChildren(
          el("p", "Выберите цель на местности.", "muted"),
        );
        const descriptor = cityTargets[kind];
        for (const item of byKind[kind]) {
          const { name, available } = target(kind, item);
          const marker = action(site, "", () => pick(kind, item), {
            className: "site-marker",
          });
          marker.setAttribute(
            "aria-label",
            name + (available ? "" : " · недоступно"),
          );
          marker.title = name;
          marker.classList.toggle("site-inactive", !available);
          marker.style.left = 5 + item.localX * 90 + "%";
          marker.style.top = 5 + item.localZ * 90 + "%";
          if (descriptor.icon.startsWith("assets/"))
            marker.append(
              art(
                kind === "mine" && item.type === "spirit"
                  ? "assets/74275.png"
                  : descriptor.icon,
              ),
            );
          else marker.textContent = descriptor.icon;
        }
      }
      for (const [kind, descriptor] of Object.entries(cityTargets)) {
        const button = action(
          filters,
          descriptor.label + " · " + byKind[kind].length,
          () => show(kind),
        );
        button.dataset.kind = kind;
      }
      show("camp");
      if (game.estate?.guild) {
        const territory = el("div", null, "actions");
        if (data.castleOwnerGuildId === game.estate.guild.id)
          action(territory, "Назначить гарнизон", async () => {
            if (!eligible()) throw new Error("EMPTY_SQUAD");
            await game.request("cities/" + data.id + "/garrison", {
              method: "PUT",
              body: { squadId: squad.value },
            });
            toast("Гарнизон назначен");
          });
        else if (["leader", "officer"].includes(game.estate.guild.role))
          action(territory, "Начать осаду", () => send("city", data.id));
        panel.append(territory);
      }
    },
    "Уровень " +
      data.level +
      " · " +
      data.settlements.length +
      " / " +
      data.capacity +
      " поселений",
  );
}
