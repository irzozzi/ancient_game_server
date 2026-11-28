import {
  $,
  action,
  art,
  block,
  count,
  el,
  heading,
  names,
  selectOptions,
  toast,
} from "./ui.js?v=6";
import { world } from "./world.js?v=6";
import { estate } from "./estate.js?v=6";
import { heroes } from "./heroes.js?v=6";
import { battle } from "./battle.js?v=6";

const scenes = { map: world, estate, heroes, battle, marches, guild };
const scene = $("#scene");
const drawer = $("#drawer");
const panel = $("#drawer-content");

const app = {
  token: sessionStorage.getItem("ancient-token"),
  owner: sessionStorage.getItem("ancient-owner"),
  tab: "map",
  continentId: null,
  player: null,
  heroCatalog: null,
  estateCatalog: null,
  battleId: null,
  version: 0,
  request,
  refresh,
  open,
  showPanel,
  closePanel,
  command,
  march,
};

function commandId() {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) =>
    byte.toString(16).padStart(2, "0"),
  ).join("");
}

async function request(path, { method = "GET", body } = {}) {
  const token = app.token;
  const response = await fetch("/api/" + path, {
    method,
    headers: {
      ...(body !== undefined && { "Content-Type": "application/json" }),
      ...(token && { Authorization: "Bearer " + token }),
    },
    body: JSON.stringify(body),
    signal: AbortSignal.timeout(16000),
    cache: "no-store",
  });
  const text = await response.text();
  let data = null;
  if (text) {
    try {
      data = JSON.parse(text);
    } catch {
      data = {
        error: text.length < 160 && !text.startsWith("<") ? text : undefined,
      };
    }
  }
  if (!response.ok) {
    if (response.status === 401 && token && app.token === token) logout();
    const error = new Error(
      data?.code ||
        data?.error ||
        data?.title ||
        "Ошибка сервера " + response.status,
    );
    error.status = response.status;
    throw error;
  }
  return data;
}

async function registeredCommand(scope, url, payload) {
  const key =
    "ancient-command:" +
    app.owner +
    ":" +
    scope +
    ":" +
    JSON.stringify(payload);
  const id = sessionStorage.getItem(key) ?? commandId();
  sessionStorage.setItem(key, id);
  try {
    const data = await request(url, {
      method: "POST",
      body: { ...payload, commandId: id },
    });
    sessionStorage.removeItem(key);
    return data;
  } catch (error) {
    if (error.status && error.status < 500) sessionStorage.removeItem(key);
    throw error;
  }
}

function command(action, targetId = "", value = "") {
  return registeredCommand(action, "estate/commands/" + action, {
    targetId,
    value,
  });
}

function march(squadId, cityId, kind, targetId) {
  return registeredCommand("march", "marches", {
    squadId,
    cityId,
    kind,
    targetId,
  });
}

async function refresh() {
  const owner = app.owner;
  const player = await request("game/player/" + encodeURIComponent(owner));
  const [heroData, squadData, heroCatalog, estateData, estateCatalog] =
    await Promise.all([
      request("heroes/my"),
      request("squads/my"),
      app.heroCatalog || request("heroes/catalog"),
      player.cityId ? request("estate/my") : null,
      player.cityId && (app.estateCatalog || request("estate/catalog")),
    ]);
  if (app.owner !== owner || !app.token) return;
  Object.assign(app, {
    player,
    heroes: heroData.heroes,
    squads: squadData.squads,
    heroCatalog,
    estate: estateData?.data ?? null,
    estateCatalog,
  });
  $("#player").textContent = player.username;
  $("#player-level").textContent = "Уровень " + player.level;
  const balances = app.estate?.wallet || player;
  const wallet = $("#wallet");
  wallet.replaceChildren();
  for (const [key, file, label] of [
    ["platinum", "97f1c", "Платина"],
    ["spiritEnergy", "74275", "Дух"],
    ["donationCoins", "93112", "Златники"],
  ]) {
    const item = el("li");
    item.title = label;
    item.append(
      art("assets/" + file + ".png", "", label),
      el("strong", count(balances[key])),
    );
    wallet.append(item);
  }
}

async function open(
  tab,
  { keepPanel = false, reload = true, keepScroll = false } = {},
) {
  if (!app.token || !scenes[tab]) return;
  const version = ++app.version;
  const changed = app.tab !== tab || !scene.firstElementChild;
  app.tab = tab;
  const scroll = keepScroll ? scene.scrollTop : 0;
  if (!keepPanel) closePanel();
  app.tick = null;
  if (changed) {
    scene.dataset.screen = tab;
    scene.replaceChildren(el("span", "Загрузка…", "scene-loading"));
  }
  if (reload) await refresh();
  if (version !== app.version || !app.token) return;
  updateNav();
  const root = el("section", null, "scene-body");
  const tick = await scenes[tab](app, root);
  if (version !== app.version || !app.token) return;
  scene.replaceChildren(root);
  scene.scrollTop = scroll;
  app.tick = tick ?? null;
}

function updateNav() {
  for (const button of $("#nav").querySelectorAll("button")) {
    const active = button.dataset.tab === app.tab;
    button.disabled =
      !!app.player && !app.player.cityId && button.dataset.tab !== "map";
    if (active) button.setAttribute("aria-current", "page");
    else button.removeAttribute("aria-current");
  }
}

function showPanel(title, build, description = "") {
  panel.replaceChildren();
  const top = el("header", null, "drawer-header");
  const name = el("h2", title);
  name.id = "drawer-title";
  const close = action(top, "", closePanel, { className: "close-panel" });
  close.append(art("assets/60329.png"));
  close.setAttribute("aria-label", "Закрыть");
  top.prepend(name);
  panel.append(top);
  if (description) panel.append(el("p", description, "muted"));
  build(panel);
  if (!drawer.open) drawer.showModal();
  drawer.scrollTop = 0;
}

function closePanel() {
  if (drawer.open) drawer.close();
}
drawer.addEventListener("click", (event) => {
  if (event.target === drawer) {
    const rect = drawer.getBoundingClientRect();
    if (
      event.clientX < rect.left ||
      event.clientX > rect.right ||
      event.clientY < rect.top ||
      event.clientY > rect.bottom
    )
      closePanel();
  }
});

function logout() {
  sessionStorage.removeItem("ancient-token");
  sessionStorage.removeItem("ancient-owner");
  Object.assign(app, {
    token: null,
    owner: null,
    tab: "map",
    player: null,
    continentId: null,
    estate: null,
    estateCatalog: null,
    selectedHeroId: null,
    selectedSquadId: null,
    roomPanel: null,
    operationPanel: null,
    battleId: null,
    tick: null,
  });
  app.version++;
  $("#connection").hidden = true;
  closePanel();
  scene.replaceChildren();
  $("#game").hidden = true;
  $("#login").hidden = false;
}
$("#logout").onclick = logout;
$("#nav").addEventListener("click", (event) => {
  const button = event.target.closest("[data-tab]");
  if (button) {
    if (button.dataset.tab === "battle" && app.tab !== "battle")
      app.battleId = null;
    open(button.dataset.tab).catch((error) => toast(error.message));
  }
});

async function start() {
  $("#login").hidden = true;
  $("#game").hidden = false;
  try {
    await open("map");
  } catch (error) {
    toast(error.message);
  }
}

$("#auth").addEventListener("submit", async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  const submitter =
    event.submitter ?? form.querySelector('button[value="login"]');
  const formData = new FormData(form);
  const buttons = [...form.querySelectorAll("button")];
  buttons.forEach((button) => (button.disabled = true));
  try {
    const session = await request("auth/" + submitter.value, {
      method: "POST",
      body: {
        username: formData.get("username"),
        password: formData.get("password"),
      },
    });
    app.token = session.token;
    app.owner = session.playerId;
    sessionStorage.setItem("ancient-token", app.token);
    sessionStorage.setItem("ancient-owner", app.owner);
    form.reset();
    await start();
  } catch (error) {
    toast(error.message);
  } finally {
    buttons.forEach((button) => (button.disabled = false));
  }
});

let polling = false;
setInterval(async () => {
  if (!app.token || document.hidden || polling || !app.tick) return;
  polling = true;
  try {
    await app.tick();
    $("#connection").hidden = true;
  } catch {
    $("#connection").textContent = "Переподключение к серверу…";
    $("#connection").hidden = false;
  } finally {
    polling = false;
  }
}, 1000);
if (app.token) start();

const marchNames = {
  camp: "Лагерь",
  dungeon: "Подземелье",
  mine: "Добыча",
  city: "Осада",
};
const marchStatuses = {
  outbound: "В пути",
  arrived: "На месте",
  gathering: "Добыча",
  battling: "Бой",
  returning: "Возвращается",
  returned: "Вернулся",
};

async function marches(game, root) {
  heading(root, "Походы");
  const list = el("div", null, "journal");
  root.append(list);
  let signature = "",
    nextPoll = 0;
  async function update() {
    const entries = await request("marches/my");
    const updated = JSON.stringify(entries);
    if (updated === signature) return;
    signature = updated;
    list.replaceChildren();
    if (!entries.length) {
      block(
        list,
        "Отряды дома",
        "Выберите на карте лагерь, шахту или подземелье.",
      );
      return;
    }
    for (const march of entries) {
      const item = block(
        list,
        marchNames[march.kind] + " · город " + march.targetCityId,
        (marchStatuses[march.status] || march.status) +
          (march.active
            ? " · " + new Date(march.arrivesAtUtc).toLocaleTimeString("ru-RU")
            : ""),
      );
      if (march.cargoAmount)
        item.append(
          el(
            "p",
            "Груз " +
              count(march.cargoAmount) +
              (march.cargoResource === "spirit" ? " духа" : " платины"),
          ),
        );
      const actions = el("div", null, "actions");
      item.append(actions);
      if (march.battleId)
        action(
          actions,
          "Смотреть бой",
          async () => {
            game.battleId = march.battleId;
            await open("battle");
          },
          { className: "gold" },
        );
      if (march.active && march.status !== "battling")
        action(actions, "Вернуть отряд", async () => {
          await request("marches/" + march.id + "/recall", { method: "POST" });
          await update();
        });
    }
  }
  await update();
  return () => {
    if (Date.now() < nextPoll) return;
    nextPoll = Date.now() + 2500;
    return update();
  };
}

async function guild(game, root) {
  heading(root, "Гильдия");
  const list = el("div", null, "journal");
  root.append(list);
  const own = game.estate?.guild;
  const renew = async (commandName, target = "", value = "") => {
    await command(commandName, target, value);
    await open("guild", { keepScroll: true });
  };
  if (!own) {
    const input = el("input");
    input.placeholder = "Название гильдии";
    input.maxLength = 40;
    input.setAttribute("aria-label", "Название гильдии");
    const create = block(
      list,
      "Основать гильдию",
      "Требуется дом гильдии · " +
        count(game.estateCatalog.provisional.guildCreationPlatinum) +
        " платины",
    );
    create.append(input);
    action(create, "Создать", () => renew("guild-create", "", input.value), {
      className: "gold",
    });
    for (const item of await request("guilds")) {
      const entry = block(list, item.name, "Участники " + item.members);
      action(entry, "Вступить", () => renew("guild-join", item.id));
    }
    return;
  }
  const info = await request("guilds/my");
  const role = { leader: "Лидер", officer: "Офицер", member: "Участник" }[
    info.role
  ];
  heading(list, own.name, role + " · " + info.members.length + " в гильдии");
  for (const help of info.helpRequests.filter(
    (entry) => entry.ownerId !== game.owner,
  )) {
    const entry = block(
      list,
      "Помощь со стройкой или производством",
      names[help.kind],
    );
    action(entry, "Помочь", async () => {
      await request("guilds/help/" + help.id, { method: "POST" });
      toast("Помощь засчитана");
      await open("guild", { keepScroll: true });
    });
  }
  const states = info.research?.progress || [];
  const activeId = info.research?.activeNodeId;
  heading(list, "Исследования");
  for (const research of game.estateCatalog.extras.research) {
    const state = states.find((item) => item.nodeId === research.id);
    const level = state?.level || 0;
    const active = activeId === research.id;
    const entry = block(
      list,
      research.name || research.id,
      "Уровень " + level + " / 5",
    );
    if (active)
      entry.append(
        el(
          "p",
          (state?.points || 0) +
            " / " +
            research.pointsPerLevel[level] +
            " очков",
          "accent",
        ),
      );
    if (!research.enabled) {
      entry.append(el("p", "Пока закрыто", "muted"));
      continue;
    }
    if (active) {
      const row = el("div", null, "actions");
      entry.append(row);
      action(
        row,
        "Взнос · 250 платины",
        () => renew("research-contribute", research.id, "platinum"),
        { className: "gold" },
      );
      action(row, "Взнос · 10 златников", () =>
        renew("research-contribute", research.id, "donation"),
      );
    } else if (info.role !== "member" && level < 5) {
      const prerequisite =
        research.predecessorId &&
        states.find((item) => item.nodeId === research.predecessorId);
      action(entry, "Изучать", () => renew("research-select", research.id), {
        disabled: !!research.predecessorId && (prerequisite?.level || 0) < 3,
      });
    }
  }
}
