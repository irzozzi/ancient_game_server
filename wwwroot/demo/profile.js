import { action, art, block, count, el, heading, toast } from "./ui.js?v=8";

const avatars = [
  ["assets/c5014.png", "Страж"],
  ["assets/4efb0.png", "Алконост"],
  ["assets/f5057.png", "Русен"],
];
export const avatar = (path) =>
  avatars.find(([file]) => file === path)?.[0] ?? avatars[0][0];

export async function profile(game, root) {
  const info = await game.request("profile/me");
  root.classList.add("profile-scene");
  const title = heading(root, "Профиль");
  action(
    title,
    "Назад",
    () => game.open(game.player.cityId ? "estate" : "map"),
    { className: "ornate-button" },
  );
  const panel = el("article", null, "profile-card ornate-panel");
  const top = el("header", null, "profile-player");
  const portrait = action(top, "", () => changeAvatar(game, info), {
    className: "profile-portrait",
  });
  portrait.setAttribute("aria-label", "Выбрать портрет");
  portrait.append(art(avatar(info.avatarUrl)));
  const titleBox = el("div");
  titleBox.append(
    el("small", info.continent ?? "Без поселения", "accent"),
    el("h3", info.username),
    el("p", "Уровень " + info.level, "muted"),
  );
  top.append(titleBox);
  panel.append(top);
  const stats = el("dl", null, "profile-stats");
  for (const [label, value] of [
    ["Мощь героев", count(info.basePower)],
    ["Победы", count(info.victories)],
    ["Гильдия", info.guild ?? "Без гильдии"],
    ["ID персонажа", info.id],
  ]) {
    const row = el("div");
    row.append(el("dt", label), el("dd", value));
    stats.append(row);
  }
  panel.append(stats);
  if (info.description) panel.append(el("p", info.description, "profile-note"));
  const actions = el("div", null, "actions profile-actions");
  if (game.player.cityId) {
    action(actions, "Герои", () => game.open("heroes"), { className: "gold" });
    action(actions, "Гильдия", () => game.open("guild"));
  }
  action(actions, "Настройки профиля", () => settings(game, info));
  action(actions, "Персонажи", game.characters);
  action(actions, "Выйти", game.logout);
  panel.append(actions);
  root.append(panel);
}

async function save(game, data) {
  await game.request("profile", { method: "PUT", body: data });
  await game.open("profile");
  toast("Профиль обновлён");
}

function changeAvatar(game, info) {
  game.showPanel("Аватар", (panel) => {
    const options = el("div", null, "profile-avatars");
    for (const [file, name] of avatars) {
      const button = action(options, "", () => save(game, { avatarUrl: file }));
      button.append(art(file), el("strong", name));
      button.setAttribute(
        "aria-pressed",
        String(avatar(info.avatarUrl) === file),
      );
    }
    panel.append(options);
  });
}

function settings(game, info) {
  game.showPanel("Настройки профиля", (panel) => {
    const card = block(panel, "Описание персонажа");
    const field = el("textarea");
    field.maxLength = 1000;
    field.value = info.description;
    field.setAttribute("aria-label", "Описание персонажа");
    card.append(field);
    action(card, "Сохранить", () => save(game, { description: field.value }), {
      className: "gold",
    });
  });
}
