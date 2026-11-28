"use strict";
const $ = (s) => document.querySelector(s),
  el = (tag, text, cls) => {
    const n = document.createElement(tag);
    if (text !== undefined) n.textContent = text;
    if (cls) n.className = cls;
    return n;
  };
const S = {
  token: sessionStorage.getItem("ancient-token"),
  owner: sessionStorage.getItem("ancient-owner"),
  tab: "map",
  templates: [],
  heroes: [],
  squads: [],
  battle: null,
  cursor: 0,
  hp: new Map(),
};
const names = {
  kapishche: "Капище",
  "platinum-workshop": "Платиновая мастерская",
  "spirit-workshop": "Мастерская духа",
  storage: "Хранилище",
  hospital: "Госпиталь",
  "guild-hall": "Дом гильдии",
  forge: "Кузница",
  garrison: "Гарнизон",
  "shard-workshop": "Мастерская осколков",
};
const errorLabels = {
  LEVEL_REQUIRED: "Сначала повысьте уровень капища или нужного здания.",
  ESTATE_LEVEL_REQUIRED: "Для этого уровня героя нужно улучшить капище.",
  INSUFFICIENT_RESOURCES: "Недостаточно ресурсов.",
  ALREADY_CLAIMED: "Стартовые герои уже получены.",
  BATTLE_ACTIVE: "Герои участвуют в бою. Дождитесь завершения.",
  MARCH_ACTIVE: "Отряд в походе. Дождитесь возвращения.",
  HERO_ALREADY_ASSIGNED: "Этот герой уже назначен в другой отряд.",
  HERO_HEALING: "Герой находится на лечении.",
  GUILD_HALL_REQUIRED: "Сначала постройте дом гильдии.",
  MEMBERSHIP_REQUIRED: "Сначала вступите в гильдию.",
  FORBIDDEN: "Для действия недостаточно прав.",
  CONTENT_UNAVAILABLE: "Этот контент пока недоступен.",
  GATHERING_ACTIVE: "Добыча ещё идёт. Дождитесь заполнения груза.",
  EMPTY_SQUAD: "Сначала назначьте героев в отряд.",
  NOT_READY: "Операция ещё не завершилась.",
  BUILDER_BUSY: "Строитель занят. Заберите завершённую постройку.",
  LEVEL_MISMATCH: "Состояние изменилось. Обновите экран.",
  HERO_HEALTH_LOW: "Герою требуется лечение.",
};
function toast(t) {
  $("#toast").textContent = errorLabels[t] || t;
  $("#toast").hidden = false;
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => ($("#toast").hidden = true), 6000);
}
async function api(path, body, method = body ? "POST" : "GET") {
  const r = await fetch("/api/" + path, {
    method,
    headers: {
      "Content-Type": "application/json",
      ...(S.token ? { Authorization: "Bearer " + S.token } : {}),
    },
    ...(body ? { body: JSON.stringify(body) } : {}),
    signal: AbortSignal.timeout(15000),
    cache: "no-store",
  });
  const raw = await r.text();
  let d;
  try {
    d = raw ? JSON.parse(raw) : null;
  } catch {
    d = { error: raw.slice(0, 120) };
  }
  if (!r.ok) {
    const error = new Error(d?.code || d?.error || "Ошибка " + r.status);
    error.status = r.status;
    if (r.status === 401 && S.token) logout();
    throw error;
  }
  return d;
}
function btn(parent, label, fn) {
  const b = el("button", label);
  b.onclick = async () => {
    b.disabled = true;
    try {
      await fn();
    } catch (e) {
      toast(e.message);
    } finally {
      b.disabled = false;
    }
  };
  parent.append(b);
  return b;
}
function card(parent, title, sub) {
  const n = el("article", undefined, "card");
  n.append(el("h3", title));
  if (sub) n.append(el("p", sub, "muted"));
  parent.append(n);
  return n;
}
function title(t, sub) {
  const c = $("#content");
  c.replaceChildren(el("h2", t));
  if (sub) c.append(el("p", sub, "muted"));
  return c;
}
function logout() {
  sessionStorage.removeItem("ancient-token");
  sessionStorage.removeItem("ancient-owner");
  S.token = null;
  $("#game").hidden = true;
  $("#login").hidden = false;
  $("#drawer").hidden = true;
}
$("#logout").onclick = logout;
$("#auth").onsubmit = async (e) => {
  e.preventDefault();
  const b = e.submitter;
  b.disabled = true;
  try {
    const f = new FormData(e.target),
      a = await api("auth/" + b.value, {
        username: f.get("username"),
        password: f.get("password"),
      });
    S.token = a.token;
    S.owner = a.playerId;
    sessionStorage.setItem("ancient-token", a.token);
    sessionStorage.setItem("ancient-owner", a.playerId);
    e.target.reset();
    await start();
  } catch (x) {
    toast(x.message);
  } finally {
    b.disabled = false;
  }
};
async function refresh() {
  const [p, h, q] = await Promise.all([
    api("game/player/" + S.owner),
    api("heroes/my"),
    api("squads/my"),
  ]);
  S.player = p;
  S.heroes = h.heroes;
  S.squads = q.squads;
  if (!S.templates.length)
    S.templates = (await api("heroes/catalog")).templates;
  S.estate = p.cityId ? (await api("estate/my")).data : null;
  if (S.estate && !S.catalog) S.catalog = await api("estate/catalog");
  $("#player").textContent = p.username + " · ур. " + p.level;
  const w = $("#wallet");
  w.replaceChildren();
  for (const [key, img, label] of [
    ["platinum", "97f1c", "Платина"],
    ["spiritEnergy", "74275", "Дух"],
    ["donationCoins", "93112", "Златники"],
  ]) {
    const n = el("span"),
      i = el("img");
    i.src = "assets/" + img + ".png";
    i.alt = label;
    n.append(
      i,
      document.createTextNode(
        Number(S.estate?.wallet?.[key] ?? p[key] ?? 0).toLocaleString("ru"),
      ),
    );
    w.append(n);
  }
}
// Keep a command ID across uncertain network failures; retry cannot charge twice.
async function command(action, targetId = "", value = "") {
  const key =
    "ancient-command:" +
    S.owner +
    ":" +
    JSON.stringify([action, targetId, value]);
  const commandId = sessionStorage.getItem(key) || crypto.randomUUID();
  sessionStorage.setItem(key, commandId);
  try {
    await api("estate/commands/" + action, { commandId, targetId, value });
    sessionStorage.removeItem(key);
  } catch (error) {
    if (error.status && error.status < 500) sessionStorage.removeItem(key);
    throw error;
  }
  await refresh();
  await render();
}
async function start() {
  $("#login").hidden = true;
  $("#game").hidden = false;
  try {
    await refresh();
    await render();
  } catch (e) {
    toast(e.message);
  }
}
$("#nav").onclick = (e) => {
  const b = e.target.closest("[data-tab]");
  if (b) {
    S.tab = b.dataset.tab;
    $("#drawer").hidden = true;
    refresh()
      .then(render)
      .catch((x) => toast(x.message));
  }
};
async function render() {
  for (const b of document.querySelectorAll("nav button"))
    b.classList.toggle("active", b.dataset.tab === S.tab);
  $("#art").style.backgroundImage =
    "url(assets/" +
    ({ map: "b10c0", estate: "cc4fa", battle: "48210" }[S.tab] || "cc4fa") +
    ".png)";
  await { map, estate, heroes, marches, guild, battle }[S.tab]();
}
async function map() {
  const c = title(
    "Макошь · земли древних",
    S.player.cityId
      ? "Выберите город и цель для похода."
      : "Выберите город первого уровня для поселения.",
  );
  c.append(el("span", "Один континент на экране · пять на сервере", "badge"));
  const cities = await api("game/cities?continentId=1"),
    field = el("div", undefined, "map");
  c.append(field);
  const xs = cities.map((x) => x.centerX),
    zs = cities.map((x) => x.centerZ),
    x0 = Math.min(...xs),
    z0 = Math.min(...zs),
    dx = Math.max(...xs) - x0 || 1,
    dz = Math.max(...zs) - z0 || 1;
  for (const city of cities) {
    const b = btn(field, String(city.level), () => cityPanel(city.id));
    b.className = "city";
    b.dataset.level = city.level;
    b.title = "Город " + city.id + " · ур. " + city.level;
    b.setAttribute("aria-label", b.title);
    b.style.left = 8 + (84 * (city.centerX - x0)) / dx + "%";
    b.style.top = 8 + (80 * (city.centerZ - z0)) / dz + "%";
  }
  field.append(
    el("div", "Цифры — уровни городов. Нажмите для исследования.", "map-key"),
  );
}
async function cityPanel(id) {
  const x = await api("game/cities/" + id),
    d = $("#drawer");
  d.hidden = false;
  d.replaceChildren();
  btn(d, "Закрыть", () => {
    d.hidden = true;
  });
  d.append(
    el("h2", x.name || "Город " + id),
    el(
      "p",
      "Уровень " + x.level + " · " + x.settlements.length + "/30 поселений",
    ),
    el("p", x.buff || ""),
  );
  if (!S.player.cityId) {
    if (x.level === 1)
      btn(d, "Основать поселение", async () => {
        await api("game/spawn", { continentId: 1, cityId: id });
        await refresh();
        d.hidden = true;
        S.tab = "estate";
        await render();
      });
    return;
  }
  const select = el("select");
  S.squads.forEach((q, i) => {
    const o = el(
      "option",
      "Отряд " + (i + 1) + " · " + q.members.length + "/5",
    );
    o.value = q.id;
    select.append(o);
  });
  d.append(select);
  btn(d, "Атаковать город", async () => {
    await api("marches", {
      squadId: select.value,
      cityId: id,
      kind: "city",
      targetId: String(id),
      commandId: crypto.randomUUID(),
    });
    d.hidden = true;
    S.tab = "marches";
    await render();
  });
  if (x.castleOwnerGuildId && x.castleOwnerGuildId === S.estate?.guild?.id)
    btn(d, "Назначить отряд в гарнизон", () =>
      api("cities/" + id + "/garrison", { squadId: select.value }, "PUT"),
    );
  for (const [kind, label, items] of [
    ["camp", "Лагеря", x.mobCamps],
    ["dungeon", "Подземелья", x.dungeons],
    ["mine", "Ресурсы", x.mines],
  ]) {
    const group = el("details");
    group.open = kind === "camp";
    group.append(el("summary", label + " · " + items.length));
    d.append(group);
    for (const item of items) {
      const n = el("div", undefined, "target");
      n.append(
        el(
          "p",
          kind === "camp"
            ? `${item.mobType} · ур. ${item.level} · ${item.isAlive ? "жив" : "восстанавливается"}`
            : kind === "mine"
              ? `${item.type} · ${item.amount}/${item.maxAmount}`
              : item.dungeonType,
        ),
      );
      btn(n, kind === "mine" ? "Добывать" : "Отправить отряд", async () => {
        await api("marches", {
          squadId: select.value,
          cityId: id,
          kind,
          targetId: String(item.id),
          commandId: crypto.randomUUID(),
        });
        d.hidden = true;
        S.tab = "marches";
        await render();
      });
      group.append(n);
    }
  }
}
async function estate() {
  const c = title(
    "Ваше поселение",
    "Все цены, ресурсы и сроки проверяет сервер.",
  );
  if (!S.estate) {
    c.append(el("p", "Сначала основайте поселение на карте."));
    return;
  }
  const e = S.estate,
    g = el("div", undefined, "grid estate-grid");
  c.append(g);
  btn(c, "Обновить состояние", async () => {
    await refresh();
    await render();
  });
  for (const kind of new Set(S.catalog.content.buildings.map((x) => x.kind))) {
    const room = e.rooms.find((x) => x.kind === kind),
      level = room?.level || 0,
      next = S.catalog.content.buildings.find(
        (x) => x.kind === kind && x.level === level + 1,
      ),
      n = card(g, names[kind] || kind, "Уровень " + level);
    if (next) {
      n.append(el("p", `${next.platinum} платины · ${next.seconds} сек.`));
      if (next.unlock > 1)
        n.append(el("small", "Нужно капище ур. " + next.unlock));
      if (next.requirements.length)
        n.append(
          el(
            "p",
            next.requirements
              .map((r) => (names[r.kind] || r.kind) + " ур. " + r.level)
              .join(", "),
            "muted",
          ),
        );
      btn(n, level ? "Улучшить" : "Построить", () => command("build", kind));
    }
    const prod = e.production.find((x) => x.roomId === room?.id);
    if (prod) {
      n.append(
        el("p", `Буфер ${Math.floor(prod.buffer)} / ${prod.bufferCapacity}`),
      );
      btn(n, "Собрать", () => command("production-claim", room.id));
    }
  }
  for (const op of e.operations) {
    const n = card(
      g,
      "Очередь · " + (names[op.roomKind] || op.kind),
      op.status === "ready"
        ? "Готово"
        : "До " + new Date(op.readyAtUtc).toLocaleTimeString(),
    );
    if (op.status === "ready") btn(n, "Забрать", () => command("claim", op.id));
  }
  const f = card(
    g,
    "Вера",
    "Временные значения баланса отмечены в серверном каталоге.",
  );
  btn(f, "Собрать веру", () => command("faith-claim"));
  f.append(
    el(
      "p",
      `Последователи: ${e.faith?.followers ?? 0} · буфер: ${Math.floor(e.faith?.buffer ?? 0)}`,
    ),
  );
  const shard = card(
    g,
    "Осколки",
    "Вид и ступень проверяются сервером по уровню мастерской.",
  );
  const kind = selectOptions([
    ["ordinary", "Обычные"],
    ["myth", "Мифические"],
    ["divine", "Божественные"],
  ]);
  const tier = selectOptions(
    Array.from({ length: 6 }, (_, i) => [String(i + 1), "Ступень " + (i + 1)]),
  );
  shard.append(kind, tier);
  btn(shard, "Начать производство", () =>
    command(
      "shards",
      "",
      kind.value === "ordinary"
        ? tier.value
        : kind.value + ":" + tier.value + ":spirit",
    ),
  );
  const forge = card(
    g,
    "Кузница · экипировка",
    "Временный баланс. Бонусы реально учитываются в бою.",
  );
  const slot = selectOptions(
    Object.entries({
      head: "Шлем",
      chest: "Доспех",
      shoulders: "Наплечники",
      legs: "Поножи",
      feet: "Обувь",
      hands: "Перчатки",
      ring: "Кольцо",
      amulet: "Амулет",
      weapon: "Оружие",
    }),
  );
  forge.append(slot);
  btn(forge, "Создать предмет", () => command("forge-craft", "", slot.value));
  for (const item of e.equipment) {
    const n = card(
      g,
      item.slot + " · ур. " + item.level,
      `Атака +${item.attack} · HP +${item.health} · броня +${item.armor}`,
    );
    const hero = heroSelect();
    n.append(hero);
    btn(n, "Надеть", () => command("equipment-equip", item.id, hero.value));
    if (item.heroId)
      btn(n, "Снять", () => command("equipment-equip", item.id, ""));
    btn(n, "Улучшить", () =>
      command("forge-upgrade", item.id, String(item.level)),
    );
  }
}
function selectOptions(options) {
  const s = el("select");
  for (const [value, label] of options) {
    const o = el("option", label);
    o.value = value;
    s.append(o);
  }
  return s;
}
function portrait(name) {
  const files = {
    Медведко: "231f0",
    Дубыня: "13124",
    Усыня: "250ac",
    Русен: "f5057",
    Алконост: "4efb0",
  };
  if (files[name]) {
    const i = el("img", undefined, "portrait");
    i.src = "assets/" + files[name] + ".png";
    i.alt = name;
    return i;
  }
  return el("div", name.slice(0, 1), "portrait monogram");
}
function template(h) {
  return S.templates.find((t) => t.id === h.templateId);
}
function heroSelect() {
  const s = el("select");
  for (const h of S.heroes) {
    const o = el("option", template(h)?.name || h.templateId);
    o.value = h.id;
    s.append(o);
  }
  return s;
}
async function heroes() {
  const c = title(
    "Герои и отряды",
    "Позиции 1–3 — первая линия, 4–5 — вторая.",
  );
  if (!S.estate) {
    c.append(el("p", "Сначала основайте поселение."));
    return;
  }
  btn(c, "Получить первых 5 героев", () => command("hero-starter"));
  btn(c, "Призвать · 100 платины", () => command("hero-summon"));
  const g = el("div", undefined, "grid");
  c.append(g);
  for (const h of S.heroes) {
    const n = card(
        g,
        template(h)?.name || h.templateId,
        `Уровень ${h.level} · ${h.stars} ★`,
      ),
      hp = S.estate.heroes.find((x) => x.id === h.id);
    n.append(el("p", "Здоровье " + Math.round((hp?.ratio ?? 1) * 100) + "%"));
    n.prepend(portrait(template(h)?.name || h.templateId));
    const blessing =
      S.estate.inventory.find((x) => x.item === "faith-blessing:" + h.id)
        ?.amount || 0;
    btn(n, "Благословение · ур. " + blessing, () =>
      command("faith-bless", h.id, String(blessing)),
    );
    btn(n, "Повысить уровень", async () => {
      await api("heroes/" + h.id + "/level-up", { expectedLevel: h.level });
      await refresh();
      await render();
    });
    btn(n, "Улучшить звезду", () =>
      command("hero-star", h.id, String(h.stars)),
    );
    btn(n, "Лечить", () => command("heal", h.id));
  }
  for (const [i, q] of S.squads.entries()) {
    const n = card(c, "Отряд " + (i + 1));
    for (let p = 1; p <= 5; p++) {
      const row = el("div", undefined, "row"),
        s = heroSelect(),
        o = el("option", "— Пусто —");
      o.value = "";
      s.prepend(o);
      s.value = q.members.find((m) => m.position === p)?.heroId || "";
      row.append(el("span", String(p)), s);
      btn(row, "Назначить", async () => {
        await api(
          "squads/" + q.id + "/members/" + p,
          s.value ? { heroId: s.value } : undefined,
          s.value ? "PUT" : "DELETE",
        );
        await refresh();
        await render();
      });
      n.append(row);
    }
  }
}
async function marches() {
  const c = title("Походы", "Мир продолжает работать при закрытом браузере."),
    items = await api("marches/my"),
    g = el("div", undefined, "grid");
  c.append(g);
  if (!items.length) c.append(el("p", "Выберите цель на карте."));
  for (const m of items) {
    const n = card(
      g,
      m.kind + " · город " + m.targetCityId,
      m.status + " · " + new Date(m.arrivesAtUtc).toLocaleTimeString(),
    );
    if (m.active)
      btn(n, "Вернуть отряд", async () => {
        await api("marches/" + m.id + "/recall", {});
        await render();
      });
    if (m.battleId)
      btn(n, "Смотреть бой", async () => {
        S.battle = m.battleId;
        S.tab = "battle";
        await render();
      });
  }
}
async function guild() {
  const c = title("Гильдия", "Общие исследования и помощь участникам."),
    g = el("div", undefined, "grid");
  c.append(g);
  if (!S.estate) return;
  if (!S.estate.guild) {
    const n = card(g, "Создать гильдию", "Необходим дом гильдии."),
      input = el("input");
    input.placeholder = "Название";
    input.maxLength = 40;
    n.append(input);
    btn(n, "Создать", () => command("guild-create", "", input.value));
    for (const x of await api("guilds")) {
      const n = card(g, x.name, x.members + " участников");
      btn(n, "Вступить", () => command("guild-join", x.id));
    }
    return;
  }
  const own = await api("guilds/my");
  card(g, own.name, own.role + " · " + own.members.length + " участников");
  for (const help of own.helpRequests) {
    const n = card(g, "Помощь · " + help.kind);
    btn(n, "Помочь", async () => {
      await api("guilds/help/" + help.id, {});
      await render();
    });
  }
  for (const r of S.catalog.extras.research) {
    const n = card(g, r.name || r.id, r.enabled ? r.effect : "Пока недоступно");
    if (r.enabled) {
      btn(n, "Выбрать", () => command("research-select", r.id));
      btn(n, "Внести · 250 платины", () =>
        command("research-contribute", r.id, "platinum"),
      );
    }
  }
}
async function battle() {
  const c = title(
    "Поле битвы",
    "Анимация показывает только уже наступившие серверные события.",
  );
  if (!S.battle) S.battle = (await api("combat/my-state")).activeBattleId;
  if (!S.battle) {
    c.append(el("p", "Отправьте отряд в лагерь или откройте бой в походах."));
    return;
  }
  S.cursor = 0;
  S.hp.clear();
  S.wave = 1;
  S.resultShown = false;
  const a = el("div", undefined, "arena");
  a.append(
    el("div", undefined, "fighters defenders"),
    el("div", undefined, "fighters attackers"),
  );
  c.append(a, el("div", undefined, "combat-log"));
  await updateBattle();
}
async function updateBattle() {
  if (!S.battle || S.tab !== "battle") return;
  const t = await api(
    "combat/battles/" + S.battle + "/timeline?cursor=" + S.cursor,
  );
  for (const f of t.fighters)
    if (!S.hp.has(f.fighterId))
      S.hp.set(f.fighterId, { ...f, current: f.health });
  for (const e of t.events) {
    const f = S.hp.get(e.targetFighterId);
    if (f)
      f.current = Math.max(
        0,
        Math.min(f.maxHealth, f.current - e.appliedDamage + e.appliedHealing),
      );
    const log = $(".combat-log");
    if (log) {
      log.prepend(
        el(
          "div",
          `${Number(e.timeSeconds).toFixed(1)} c · ${e.dodged ? "уклонение" : e.appliedHealing ? "лечение +" + Math.round(e.appliedHealing) : "урон " + Math.round(e.appliedDamage) + (e.critical ? " · крит!" : "")}`,
        ),
      );
      while (log.children.length > 30) log.lastChild.remove();
    }
  }
  S.cursor = t.cursor;
  S.wave = t.events.at(-1)?.wave || S.wave;
  for (const [side, selector] of [
    [1, ".attackers"],
    [2, ".defenders"],
  ]) {
    const root = $(selector);
    if (!root) continue;
    root.replaceChildren();
    for (const f of S.hp.values()) {
      if (f.side !== side || (side === 2 && f.wave !== S.wave)) continue;
      const n = el(
        "div",
        undefined,
        "fighter" + (f.current < 0.000001 ? " dead" : ""),
      );
      n.append(
        portrait(f.name),
        el("b", f.name),
        el(
          "small",
          `${Math.ceil(f.current < 0.000001 ? 0 : f.current)} / ${Math.ceil(f.maxHealth)}`,
        ),
      );
      const bar = el("progress");
      bar.max = f.maxHealth;
      bar.value = f.current;
      n.append(bar);
      if (
        t.events.some(
          (e) => e.targetFighterId === f.fighterId && e.appliedDamage > 0,
        )
      )
        n.classList.add("hit");
      root.append(n);
    }
  }
  if (t.complete && !S.resultShown) {
    S.resultShown = true;
    const r = await api("combat/battles/" + S.battle);
    toast(
      "Бой завершён · " +
        ({
          1: "Победа атакующих",
          2: "Победа защитников",
          3: "Ничья",
          4: "Оба отряда выбыли",
        }[r.result?.outcome] || "Результат сохранён"),
    );
  }
}
setInterval(async () => {
  if (!S.token || S.polling || document.hidden) return;
  S.polling = true;
  try {
    if (S.tab === "battle") await updateBattle();
    else if (S.tab === "marches") await marches();
    else await api("game/ping");
    $("#connection").textContent =
      "● Сервер на связи · " + new Date().toLocaleTimeString();
  } catch {
    $("#connection").textContent = "Повторное соединение…";
  } finally {
    S.polling = false;
  }
}, 2000);
if (S.token) start();
