import {
  action,
  art,
  block,
  clock,
  count,
  el,
  gameIcon,
  heading,
  names,
  toast,
} from "./ui.js?v=8";
import { cityName } from "./atlas.js?v=8";
import { goToRoom, roomNextStep } from "./estate.js?v=11";
import { travelView } from "./world.js?v=14";

const roles = { leader: "Лидер", officer: "Офицер", member: "Участник" };
const areas = [
  ["territories", "Территории", "map"],
  ["members", "Участники", "helmets"],
  ["tasks", "Задания гильдии", "ledger"],
  ["war", "Война гильдии", "flag"],
  ["research", "Наука", "book-ordinary"],
  ["help", "Помощь", "chest"],
  ["journal", "Журнал", "ledger"],
  ["admission", "Вступление", "guild"],
  ["settings", "Настройки", "guild"],
];

export async function guild(game, root) {
  root.classList.add("guild-scene");
  if (!game.estate?.guild) {
    heading(root, "Гильдии");
    return directory(game, root);
  }
  const info = await game.request("guilds/my");
  const page = game.guildPage ?? "home";
  const change = (next, into = "") => {
    game.guildPage = next;
    game.guildFilter = into;
    return game.open("guild", { reload: false });
  };
  const title = heading(
    root,
    areas.find(([id]) => id === page)?.[1] ?? "Гильдия",
  );
  if (page !== "home") action(title, "К гильдии", () => change("home"));
  const renew = async (command, target = "", value = "") => {
    await game.command(command, target, value);
    await game.open("guild", { keepScroll: true });
  };
  if (page === "home") {
    const banner = el("article", null, "guild-banner");
    const infoBlock = el("div");
    infoBlock.append(
      el("h3", info.name),
      el("p", "Лидер · " + (info.leader?.username ?? "—")),
      el("p", "Базовая мощь · " + count(info.power)),
      el("p", "Участники · " + info.members.length + " / " + info.memberLimit),
      el("small", roles[info.role]),
    );
    banner.append(gameIcon("guild"), infoBlock);
    const announcement = el(
      "p",
      info.announcement || "Приветствие гильдии пока пустое.",
      "guild-announcement",
    );
    const grid = el("div", null, "guild-links");
    for (const [id, label, icon] of areas) {
      const tile = action(grid, "", () => change(id), {
        className: "guild-tile",
      });
      tile.append(gameIcon(icon), el("span", label));
    }
    root.append(banner, announcement, grid);
    return;
  }
  const list = el("div", null, "guild-list");
  root.append(list);
  if (page === "territories" || page === "war")
    return territories(game, list, change, page);
  if (page === "members") return members(game, list, info, renew);
  if (page === "tasks") return tasks(game, list, renew);
  if (page === "journal") return journal(game, list, change);
  if (page === "research") return research(game, list, info, renew);
  if (page === "help") {
    const others = info.helpRequests.filter(
      (item) => item.ownerId !== game.owner,
    );
    for (const item of others) {
      const entry = block(
        list,
        info.members.find((member) => member.playerId === item.ownerId)
          ?.username ?? "Согильдиец",
        names[item.kind] ?? item.kind,
      );
      action(
        entry,
        "Помочь",
        async () => {
          await game.request("guilds/help/" + item.id, { method: "POST" });
          await game.open("guild", { keepScroll: true });
          toast("Помощь засчитана");
        },
        { className: "gold" },
      );
    }
    if (!others.length)
      list.append(el("p", "Запросов помощи пока нет.", "guild-empty"));
    return;
  }
  if (page === "admission") {
    block(
      list,
      "Свободное вступление",
      "Игроки с домом гильдии могут вступить сами, пока есть места.",
    );
    return;
  }
  if (info.role !== "member") {
    const entry = block(list, "Приветствие");
    const input = el("input");
    input.maxLength = 80;
    input.value = info.announcement;
    input.setAttribute("aria-label", "Приветствие гильдии");
    entry.append(input);
    action(
      entry,
      "Сохранить",
      () => renew("guild-announcement", "", input.value),
      { className: "gold" },
    );
  }
  action(list, "Покинуть гильдию", () =>
    game.showPanel("Покинуть гильдию?", (panel) => {
      action(
        panel,
        "Покинуть",
        async () => {
          await game.command("guild-leave");
          game.guildPage = "home";
          return game.open("guild");
        },
        { className: "gold" },
      );
    }),
  );
}

async function directory(game, root) {
  const list = el("div", null, "guild-list");
  root.append(list);
  const hasHall = game.estate.rooms.some(
    (room) => room.kind === "guild-hall" && room.level > 0,
  );
  const price = game.estateCatalog.provisional.guildCreationPlatinum;
  const create = block(
    list,
    "Основать гильдию",
    price > 0 ? count(price) + " платины" : "Бесплатно",
  );
  create.prepend(gameIcon("guild"));
  const apply = async (command, id = "", value = "") => {
    await game.command(command, id, value);
    game.guildPage = "home";
    return game.open("guild");
  };

  if (!hasHall) {
    const hall = game.estateCatalog.content.buildings.find(
      (building) => building.kind === "guild-hall" && building.level === 1,
    );
    const requirement = hall
      ? "Дом гильдии открывается на " + hall.unlock + "-м уровне капища."
      : "Для создания гильдии нужен дом гильдии.";
    create.append(el("p", requirement));
    const building = game.estate.operations.find(
      (operation) => operation.kind === "build",
    );
    const nextRoom = building?.roomKind ?? roomNextStep(game, "guild-hall", 1);
    if (building)
      create.append(
        el("p", "Завершите текущую стройку, чтобы продолжить.", "muted"),
      );
    action(
      create,
      "Открыть «" + names[nextRoom] + "»",
      () => goToRoom(game, nextRoom),
      { className: "gold" },
    );
  } else {
    const form = el("form");
    const label = el("label", "Название гильдии");
    const input = el("input");
    input.name = "name";
    input.placeholder = "3–40 символов";
    input.required = true;
    input.minLength = 3;
    input.maxLength = 40;
    label.append(input);
    const submit = el("button", "Создать", "gold");
    submit.type = "submit";
    form.append(label, submit);
    create.append(form);
    input.addEventListener("input", () => input.setCustomValidity(""));
    form.addEventListener("submit", async (event) => {
      event.preventDefault();
      if (submit.disabled) return;
      const name = input.value.trim();
      if (name.length < 3) {
        input.setCustomValidity("Введите от 3 до 40 символов.");
        input.reportValidity();
        return;
      }
      submit.disabled = true;
      try {
        await apply("guild-create", "", name);
        toast("Гильдия создана");
      } catch (error) {
        if (error.message === "INVALID_NAME") {
          input.setCustomValidity(
            "Введите название от 3 до 40 символов без управляющих знаков.",
          );
          input.reportValidity();
        } else {
          toast(error.message);
        }
      } finally {
        submit.disabled = false;
      }
    });
  }

  for (const item of await game.request("guilds")) {
    const entry = block(list, item.name, "Участники · " + item.members);
    if (hasHall) action(entry, "Вступить", () => apply("guild-join", item.id));
  }
}

function subnav(list, options, choice, change) {
  const nav = el("nav", null, "subnav");
  for (const [id, label] of options) {
    const button = action(nav, label, () => change(id));
    if (choice === id) button.setAttribute("aria-current", "page");
  }
  list.append(nav);
}

async function territories(game, list, change, page) {
  const data = await game.request("guilds/my/territories");
  const current = game.guildFilter || (page === "war" ? "available" : "owned");
  subnav(
    list,
    [
      ["owned", "Занято"],
      ["available", "Можно захватить"],
    ],
    current,
    (tab) => change(page, tab),
  );
  const cities = current === "owned" ? data.owned : data.candidates;
  for (const city of cities) {
    const card = el("article", null, "territory-card");
    const content = el("div");
    content.append(
      el("h3", cityName(city)),
      el(
        "p",
        "Уровень " +
          city.level +
          " · X:" +
          Math.round(city.centerX) +
          " Y:" +
          Math.round(city.centerZ),
        "muted",
      ),
    );
    if (city.buff) content.append(el("p", city.buff, "accent"));
    action(content, "На карте", () => travelView(game, city.id), {
      className: "guild-blue",
    });
    card.append(gameIcon("city"), content);
    list.append(card);
  }
  if (!cities.length)
    list.append(
      el(
        "p",
        current === "owned"
          ? "У гильдии пока нет городов."
          : "Нет доступных городов.",
        "guild-empty",
      ),
    );
  list.append(
    el(
      "p",
      "Городов во владении · " + data.controlled + " / " + data.limit,
      "guild-empty",
    ),
  );
}

function members(game, list, info, renew) {
  const lead = info.members.find((member) => member.role === "leader");
  if (lead) {
    const leader = el("article", null, "guild-leader");
    leader.append(
      gameIcon("guild"),
      el("h3", lead.username),
      el("p", "Лидер · ур. " + lead.level + " · мощь " + count(lead.power)),
    );
    list.append(leader);
  }
  for (const role of ["officer", "member"]) {
    const roster = info.members.filter((item) => item.role === role);
    const group = el("section");
    group.append(
      el(
        "h3",
        (role === "officer" ? "Офицеры" : "Участники") + " · " + roster.length,
        "guild-band",
      ),
    );
    const grid = el("div", null, "guild-member-grid");
    for (const item of roster) {
      const card = el("article", null, "guild-member");
      card.append(
        art("assets/c5014.png"),
        el("strong", item.username),
        el("small", "Ур. " + item.level + " · " + count(item.power)),
        el("small", "Вход " + formatTime(item.lastLogin)),
      );
      if (info.role === "leader" && item.playerId !== game.owner) {
        const button = action(card, "Роль", () =>
          game.showPanel(item.username, (panel) => {
            action(
              panel,
              role === "officer" ? "Сделать участником" : "Назначить офицером",
              async () => {
                await renew(
                  "guild-role",
                  item.playerId,
                  role === "officer" ? "member" : "officer",
                );
              },
              { className: "gold" },
            );
            action(panel, "Передать лидерство", () =>
              game.showPanel(
                "Передать лидерство?",
                (confirmation) => {
                  action(
                    confirmation,
                    "Передать",
                    () => renew("guild-transfer", item.playerId),
                    { className: "gold" },
                  );
                },
                item.username,
              ),
            );
          }),
        );
        button.classList.add("role-edit");
      }
      grid.append(card);
    }
    group.append(grid);
    list.append(group);
  }
}

const formatTime = (text) =>
  text && !text.startsWith("0001")
    ? new Date(text).toLocaleString("ru-RU", {
        day: "2-digit",
        month: "2-digit",
        hour: "2-digit",
        minute: "2-digit",
      })
    : "—";

async function journal(game, list, change) {
  const category = game.guildFilter || "";
  subnav(
    list,
    [
      ["", "Все"],
      ["battle", "Бой"],
      ["members", "Участники"],
      ["research", "Наука"],
    ],
    category,
    (tab) => change("journal", tab),
  );
  const entries = await game.request(
    "guilds/my/journal" + (category ? "?category=" + category : ""),
  );
  let last = "";
  for (const entry of entries) {
    const date = new Date(entry.occurredAtUtc);
    const day = date.toLocaleDateString("ru-RU");
    if (day !== last) list.append(el("h3", day, "guild-band"));
    last = day;
    const row = el("article", null, "guild-event");
    row.dataset.category = entry.category;
    row.append(
      gameIcon(
        { battle: "flag", members: "helmets", research: "ledger" }[
          entry.category
        ],
      ),
      el("p", entry.text),
      el("time", date.toLocaleTimeString("ru-RU")),
    );
    row.lastElementChild.dateTime = entry.occurredAtUtc;
    list.append(row);
  }
  if (!entries.length)
    list.append(el("p", "Событий в этой категории пока нет.", "guild-empty"));
}

async function tasks(game, list, renew) {
  const tasks = await game.request("guilds/my/tasks");
  const top = el("div", null, "guild-tasks-header");
  const countdown = el("p", "", "guild-empty");
  const reset = Date.parse(tasks[0]?.resetsAtUtc);
  const tick = () => {
    countdown.textContent =
      "До обновления " + clock((reset - Date.now()) / 1000);
  };
  if (Number.isFinite(reset)) tick();
  top.append(countdown);
  list.append(top);
  for (const task of tasks) {
    const row = el("article", null, "guild-task");
    const done = task.progress >= task.goal;
    row.classList.toggle("claimable", done && !task.claimed);
    const info = el("div");
    info.append(
      el("h3", task.name),
      el("p", "Прогресс " + task.progress + " / " + task.goal, "accent"),
    );
    const reward = el("div", null, "task-reward");
    reward.append(art("assets/93112.png"), el("span", count(task.donation)));
    if (task.claimed) info.append(el("small", "Награда получена"));
    else if (done)
      action(info, "Забрать", () => renew("guild-task-claim", task.id), {
        className: "gold",
      });
    else
      action(info, "На карту", () => game.open("map"), {
        className: "guild-blue",
      });
    row.append(info, reward);
    list.append(row);
  }
  return Number.isFinite(reset) ? tick : null;
}

function research(game, list, info, renew) {
  const states = info.research?.progress ?? [];
  const activeId = info.research?.activeNodeId;
  for (const study of game.estateCatalog.extras.research) {
    const state = states.find((entry) => entry.nodeId === study.id);
    const level = state?.level ?? 0;
    const entry = block(
      list,
      study.name,
      "Уровень " + level + " / " + study.pointsPerLevel.length,
    );
    if (!study.enabled) {
      entry.append(el("p", "Пока закрыто", "muted"));
      continue;
    }
    if (activeId === study.id) {
      entry.append(
        el(
          "p",
          (state?.points ?? 0) + " / " + study.pointsPerLevel[level] + " очков",
          "accent",
        ),
      );
      action(
        entry,
        "Взнос · 250 платины",
        () => renew("research-contribute", study.id, "platinum"),
        { className: "gold" },
      );
      action(entry, "Взнос · 10 златников", () =>
        renew("research-contribute", study.id, "donation"),
      );
    } else if (info.role !== "member" && level < study.pointsPerLevel.length) {
      const predecessor = states.find(
        (item) => item.nodeId === study.predecessorId,
      );
      action(entry, "Изучать", () => renew("research-select", study.id), {
        disabled: !!study.predecessorId && (predecessor?.level ?? 0) < 3,
      });
    }
  }
}
