export const $ = (selector) => document.querySelector(selector);

export function el(tag, text, className) {
  const element = document.createElement(tag);
  if (text != null) element.textContent = text;
  if (className) element.className = className;
  return element;
}

const errors = {
  LEVEL_REQUIRED: "Сначала повысьте уровень игрока, капища или нужной комнаты.",
  ROOM_REQUIRED: "Сначала постройте нужную комнату.",
  ESTATE_LEVEL_REQUIRED: "Для этого уровня героя нужно улучшить капище.",
  INSUFFICIENT_RESOURCES: "Недостаточно ресурсов.",
  ALREADY_CLAIMED: "Стартовые герои уже получены.",
  BATTLE_ACTIVE: "Герои участвуют в бою. Дождитесь завершения.",
  MARCH_ACTIVE: "Отряд в походе.",
  SQUAD_BUSY: "Этот отряд уже занят.",
  HERO_ALREADY_ASSIGNED: "Герой уже в отряде.",
  HERO_HEALING: "Герой находится на лечении.",
  HOSPITAL_REQUIRED: "Сначала постройте госпиталь.",
  GUILD_HALL_REQUIRED: "Сначала постройте дом гильдии.",
  MEMBERSHIP_REQUIRED: "Сначала вступите в гильдию.",
  TRANSFER_LEADERSHIP_FIRST:
    "Перед выходом передайте лидерство другому участнику.",
  FORBIDDEN: "Для действия недостаточно прав.",
  CONTENT_UNAVAILABLE: "Этот контент пока недоступен.",
  GATHERING_ACTIVE: "Добыча ещё идёт.",
  EMPTY_SQUAD: "Сначала назначьте героев в отряд.",
  NOT_READY: "Операция ещё не завершилась.",
  BUILDER_BUSY: "Строитель занят. Заберите завершённую постройку.",
  ROOM_BUSY: "Комната уже занята.",
  LEVEL_MISMATCH: "Состояние изменилось. Откройте экран заново.",
  HERO_WOUNDED: "Герою из этого отряда требуется лечение.",
  FORGE_REQUIRED: "Сначала постройте кузницу.",
  NOT_FOUND: "Объект больше недоступен. Обновите экран.",
  BAD_CREDENTIALS: "Проверьте логин и пароль.",
  INVALID_CREDENTIALS:
    "Логин: 3–20 букв, цифр или знаков «. _ -». Пароль: от 6 символов и до 72 байт.",
  LOGIN_TAKEN: "Этот логин занят.",
  CHARACTER_NAME_TAKEN: "Это имя персонажа занято.",
  CHARACTER_LIMIT: "Достигнут лимит персонажей.",
  CITY_UNAVAILABLE: "В этом городе больше нельзя основать поселение.",
  CONTINENT_LOCKED: "Доступ на континент пока закрыт.",
  STAGE_LOCKED: "Сначала пройдите предыдущий этап.",
  CAMPAIGN_ACTIVE: "Завершите текущий бой кампании.",
  PLAYER_BUSY: "Этот отряд уже занят.",
  SUMMON_TYPE_REQUIRED: "Выберите тип призыва.",
  BOOK_REQUIRED: "Нужна книга этого типа.",
  DAILY_LIMIT: "Дневной лимит уже достигнут.",
  GIFT_CLAIMED: "Сегодня подарок уже получен.",
  PAYMENTS_UNAVAILABLE: "Сейчас доступен просмотр наборов.",
  TASK_CLAIMED: "Награда уже получена.",
  TASK_INCOMPLETE: "Задание ещё не выполнено.",
  "Failed to fetch": "Связь с сервером прервалась.",
};
let toastTimer;
export function toast(message) {
  const modal = $("#drawer");
  let box = modal.open ? modal.querySelector(".drawer-toast") : $("#toast");
  if (!box) {
    box = el("p", null, "drawer-toast accent");
    box.setAttribute("role", "alert");
    $("#drawer-content").prepend(box);
  }
  box.textContent = Object.hasOwn(errors, message) ? errors[message] : message;
  box.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => (box.hidden = true), 5100);
}

export function action(
  parent,
  label,
  run,
  { className = "", disabled = false } = {},
) {
  const button = el("button", label, className);
  button.type = "button";
  button.disabled = disabled;
  button.addEventListener("click", async () => {
    button.disabled = true;
    try {
      await run();
    } catch (error) {
      toast(error.message);
    } finally {
      button.disabled = disabled;
    }
  });
  parent.append(button);
  return button;
}

export function selectOptions(options, label) {
  const select = el("select");
  select.setAttribute("aria-label", label);
  for (const [value, text] of options) select.add(new Option(text, value));
  return select;
}

export function heading(parent, title, detail) {
  const header = el("div", null, "scene-heading");
  header.append(el("h2", title));
  if (detail) header.append(el("p", detail));
  parent.append(header);
  return header;
}

export function block(parent, title, description) {
  const section = el("section", null, "info-block");
  section.append(el("h3", title));
  if (description) section.append(el("p", description));
  parent.append(section);
  return section;
}

export function art(path, className = "", alt = "") {
  const image = el("img", null, className);
  image.src = path;
  image.alt = alt;
  image.decoding = "async";
  image.draggable = false;
  return image;
}

export const names = {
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

export function clock(seconds) {
  const total = Math.max(0, Math.ceil(seconds));
  const minutes = Math.floor(total / 60);
  return minutes + ":" + String(total % 60).padStart(2, "0");
}

export function meter(value, max, label) {
  const bar = el("progress");
  bar.max = Math.max(max, 1);
  bar.value = Math.max(0, value);
  bar.setAttribute("aria-label", label);
  return bar;
}

export const number = new Intl.NumberFormat("ru-RU", {
  maximumFractionDigits: 0,
});
export const count = (value) => number.format(value ?? 0);
export const portraits = {
  "heroes.hero.medvedko": "assets/231f0.png",
  "heroes.hero.dubynya": "assets/13124.png",
  "heroes.hero.usynya": "assets/250ac.png",
  "heroes.hero.rusen": "assets/f5057.png",
  "heroes.hero.alkonost": "assets/4efb0.png",
};
export const figures = {
  "heroes.hero.medvedko": "assets/1d423.png",
  "heroes.hero.veles": "assets/59964.png",
  "heroes.hero.dana": "assets/866f6.png",
  "heroes.hero.alkonost": "assets/85507.png",
  "heroes.hero.zhiva": "assets/434e5.png",
};
export function portrait(templateId, name, full = false) {
  const source =
    (full && figures[templateId]) ||
    portraits[templateId] ||
    figures[templateId];
  return source
    ? art(source, full && figures[templateId] ? "figure" : "portrait")
    : el("span", name?.slice(0, 1) || "•", "portrait monogram");
}

export const gameIcon = (name) => el("span", null, "game-icon icon-" + name);

export function supplyTiles(reward) {
  const list = el("ul", null, "supply-tiles");
  for (const [key, label, icon] of [
    ["platinum", "Платина", "97f1c"],
    ["spirit", "Энергия духа", "74275"],
    ["zlatniki", "Златники", "93112"],
    ["boosters", "Ускорение 5 мин.", null],
  ]) {
    if (!reward[key]) continue;
    const tile = el("li");
    tile.title = label;
    tile.append(
      icon ? art("assets/" + icon + ".png") : gameIcon("ledger"),
      el("strong", count(reward[key])),
      el("small", label),
    );
    list.append(tile);
  }
  return list;
}
