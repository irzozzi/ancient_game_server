import { $, action, art, block, count, el, heading, toast } from "./ui.js?v=8";
import { world, worldAtlas } from "./world.js?v=14";
import { estate } from "./estate.js?v=11";
import { heroes } from "./heroes.js?v=8";
import { battle } from "./battle.js?v=8";

import { sessionScreens } from "./session.js?v=8";
import { exchange, market, stash } from "./market.js?v=8";
import { campaign } from "./campaign.js?v=8";
import { guild } from "./guild.js?v=14";

import { profile, avatar } from "./profile.js?v=8";
import { guide } from "./guide.js?v=11";

const scenes = {
  map: world,
  atlas: worldAtlas,
  estate,
  heroes,
  battle,
  marches,
  guild,
  campaign,
  market,
  exchange,
  stash,
  profile,
  guide,
};
const scene = $("#scene");
const drawer = $("#drawer");
const panel = $("#drawer-content");

const app = {
  token: sessionStorage.getItem("ancient-token"),
  owner: sessionStorage.getItem("ancient-owner"),
  accountToken: sessionStorage.getItem("ancient-account"),
  accountLogin: "",
  tab: "estate",
  continentId: null,
  player: null,
  heroCatalog: null,
  estateCatalog: null,
  battleId: null,
  version: 0,
  request,
  open,
  showPanel,
  closePanel,
  command,
  march,
  logout,
  resume,
  characters: () => session.characters(true),
  registeredCommand,
};
const session = sessionScreens(app, enter, leaveCharacter);

const fullscreen = $("#fullscreen");
const installed = matchMedia(
  "(display-mode: standalone), (display-mode: fullscreen)",
);
const phoneInstall =
  /iPhone|iPad|iPod/.test(navigator.userAgent) ||
  (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
const nativeFullscreen =
  document.fullscreenEnabled &&
  typeof document.documentElement.requestFullscreen === "function";

function updateFullscreenButton() {
  const active = Boolean(document.fullscreenElement);
  const label = active ? "Выйти из полноэкранного режима" : "На весь экран";
  fullscreen.hidden =
    !active &&
    (installed.matches ||
      navigator.standalone === true ||
      (!nativeFullscreen && !phoneInstall));
  fullscreen.setAttribute("aria-label", label);
  fullscreen.title = label;
}

fullscreen.addEventListener("click", async () => {
  if (nativeFullscreen) {
    try {
      if (document.fullscreenElement) await document.exitFullscreen();
      else await document.documentElement.requestFullscreen();
      return;
    } catch {
      if (!phoneInstall) {
        toast("Браузер не смог включить полноэкранный режим.");
        return;
      }
    }
  }
  showPanel("На весь экран", (content) => {
    const steps = el("ol");
    for (const step of [
      "В Chrome нажмите «Поделиться» у адресной строки.",
      "Выберите «На экран Домой», включите «Открывать как веб‑приложение», если такой переключатель есть, и нажмите «Добавить».",
      "Откройте «Древние» с домашнего экрана.",
    ])
      steps.append(el("li", step));
    content.append(steps);
  });
});
document.addEventListener("fullscreenchange", updateFullscreenButton);
installed.addEventListener("change", updateFullscreenButton);
updateFullscreenButton();

function commandId() {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) =>
    byte.toString(16).padStart(2, "0"),
  ).join("");
}

let restoring;
async function request(
  path,
  { method = "GET", body, auth = "game", retry = true } = {},
) {
  const token = auth === "account" ? app.accountToken : auth && app.token;
  const response = await fetch("/api/" + path, {
    method,
    headers: {
      ...(body !== undefined && { "Content-Type": "application/json" }),
      ...(token && { Authorization: "Bearer " + token }),
    },
    body: JSON.stringify(body),
    signal: AbortSignal.timeout?.(16000),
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
    if (
      response.status === 401 &&
      token &&
      retry &&
      (auth === "account" ? app.accountToken : app.token) === token
    ) {
      try {
        restoring ??= request("session/web", { auth: false }).finally(() => {
          restoring = null;
        });
        const saved = await restoring;
        const same =
          auth === "account"
            ? app.accountLogin === saved.login
            : saved.game?.playerId === app.owner;
        if (
          same &&
          (auth === "account" ? saved.accountToken : saved.game?.token)
        ) {
          if (auth === "account") app.accountToken = saved.accountToken;
          else app.token = saved.game.token;
          return request(path, { method, body, auth, retry: false });
        }
      } catch (error) {
        if (error.status !== 401) throw error;
      }
      if ((auth === "account" ? app.accountToken : app.token) === token) {
        app.accountToken = null;
        leaveCharacter();
        session.credentials("login");
      }
    }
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

async function registeredCommand(scope, url, payload, auth = "game") {
  const key =
    "ancient-command:" +
    (auth === "account" ? app.accountLogin : app.owner) +
    ":" +
    scope +
    ":" +
    url +
    ":" +
    JSON.stringify(payload);
  const id = sessionStorage.getItem(key) ?? commandId();
  sessionStorage.setItem(key, id);
  try {
    const data = await request(url, {
      method: "POST",
      auth,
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

async function refresh(version) {
  const owner = app.owner;
  const player = await request("game/player/" + encodeURIComponent(owner));
  const [heroData, squadData, heroCatalog, estateData, estateCatalog] =
    await Promise.all([
      request("heroes/my"),
      request("squads/my"),
      app.heroCatalog || request("heroes/catalog"),
      player.cityId ? loadEstate() : null,
      player.cityId && (app.estateCatalog || request("estate/catalog")),
    ]);
  if (version !== app.version || app.owner !== owner || !app.token) return;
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
  $(".identity img").src = avatar(player.avatarUrl);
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

async function loadEstate() {
  try {
    return await request("estate/my");
  } catch (error) {
    if (error.status !== 404 || !app.token) throw error;
    try {
      await registeredCommand("estate-provision", "estate/provision", {});
    } catch (failure) {
      if (failure.message !== "ALREADY_CLAIMED") throw failure;
    }
    return request("estate/my");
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
  const previousTick = app.tick;
  app.tick = null;
  if (changed) {
    scene.dataset.screen = tab;
    scene.replaceChildren(el("span", "Загрузка…", "scene-loading"));
  }
  if (reload) {
    try {
      await refresh(version);
    } catch (error) {
      if (version === app.version && !changed) app.tick = previousTick;
      throw error;
    }
  }
  if (version !== app.version || !app.token) return;
  if (tab === "estate" && !app.player.cityId)
    return open("map", { reload: false });
  updateNav();
  const root = el("section", null, "scene-body");
  const tick = await scenes[tab](app, root);
  if (version !== app.version || !app.token) return;
  scene.replaceChildren(root);
  scene.scrollTop = scroll;
  app.tick = tick ?? null;
  return true;
}

function updateNav() {
  for (const button of $("#game").querySelectorAll("[data-tab]")) {
    const visibleTab =
      app.tab === "battle"
        ? app.battleFrom === "marches"
          ? "map"
          : "campaign"
        : app.tab === "atlas" || app.tab === "marches"
          ? "map"
          : app.tab;
    const active = button.dataset.tab === visibleTab;
    button.disabled =
      !!app.player &&
      !app.player.cityId &&
      !["map", "profile"].includes(button.dataset.tab);
    if (active) button.setAttribute("aria-current", "page");
    else button.removeAttribute("aria-current");
  }
}

function showPanel(
  title,
  build,
  description = "",
  { keepScroll = false } = {},
) {
  const scroll = keepScroll ? drawer.scrollTop : 0;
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
  drawer.scrollTop = scroll;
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

function leaveCharacter() {
  sessionStorage.removeItem("ancient-token");
  sessionStorage.removeItem("ancient-owner");
  Object.assign(app, {
    token: null,
    owner: null,
    tab: "estate",
    player: null,
    continentId: null,
    estate: null,
    estateCatalog: null,
    selectedHeroId: null,
    selectedSquadId: null,
    battleId: null,
    battleFrom: null,
    replayRequested: null,
    worldCityId: null,
    worldCamera: null,
    atlasContinentId: null,
    guildPage: null,
    guildFilter: null,
    campaignChapter: null,
    marketCategory: null,
    stashCategory: null,
    tick: null,
  });
  app.version++;
  $("#connection").hidden = true;
  closePanel();
  scene.replaceChildren();
  $("#game").hidden = true;
}

async function logout() {
  await request("session/web/logout", { method: "POST", auth: false });
  sessionStorage.removeItem("ancient-account");
  app.accountToken = null;
  app.accountLogin = "";
  leaveCharacter();
  session.credentials();
}

async function resume(data) {
  app.accountToken = data.accountToken ?? null;
  app.accountLogin = data.login ?? "";
  sessionStorage.removeItem("ancient-account");
  if (data.game) return enter(data.game);
  return session.characters();
}

$("#game").addEventListener("click", (event) => {
  const button = event.target.closest("button[data-tab]");
  if (button && !button.disabled)
    open(button.dataset.tab).catch((error) => toast(error.message));
});

async function enter(selected) {
  app.token = selected.token;
  app.owner = selected.playerId;
  sessionStorage.removeItem("ancient-token");
  sessionStorage.removeItem("ancient-owner");
  closePanel();
  $("#login").hidden = true;
  $("#game").hidden = false;
  try {
    await open("estate");
  } catch (error) {
    toast(error.message);
  }
}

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
async function boot() {
  const gate = $("#login");
  gate.replaceChildren(el("span", "Загружаю персонажа…", "scene-loading"));
  try {
    const durable = await request("session/web", { auth: false }).catch(
      allowExpired,
    );
    if (durable) return resume(durable);
    if (app.accountToken) {
      const saved = await request("session/web/remember-account", {
        method: "POST",
        auth: "account",
        body: { playerId: app.owner },
        retry: false,
      }).catch(allowExpired);
      if (saved && (!app.owner || saved.game?.playerId === app.owner))
        return resume(saved);
    }
    if (app.token) {
      const saved = await request("session/web/remember-player", {
        method: "POST",
        retry: false,
      }).catch(allowExpired);
      if (saved) return resume(saved);
    }
    app.accountToken = null;
    leaveCharacter();
    session.credentials();
  } catch (error) {
    gate.replaceChildren();
    const message = block(
      gate,
      "Сервер пока недоступен",
      "Подключитесь снова, чтобы открыть сохранённого персонажа.",
    );
    action(message, "Повторить", boot, { className: "gold" });
  }
}
function allowExpired(error) {
  if (error.status === 401) return null;
  throw error;
}
boot();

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
            game.battleFrom = "marches";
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
