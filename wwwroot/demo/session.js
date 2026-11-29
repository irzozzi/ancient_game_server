import { $, action, art, el, toast } from "./ui.js?v=8";
import { atlas, cityName } from "./atlas.js?v=8";

export function sessionScreens(game, enter, leaveCharacter) {
  const gate = $("#login");
  let revision = 0;
  let activeLogin = "";
  let mode = "login";

  function mount(title, className = "") {
    const version = ++revision;
    gate.hidden = false;
    $("#game").hidden = true;
    const board = el("section", null, "session-card ornate-panel " + className);
    const header = el("header", null, "session-title");
    header.append(el("h1", title));
    board.append(header);
    gate.replaceChildren(board);
    header.querySelector("h1").tabIndex = -1;
    header.querySelector("h1").focus({ preventScroll: true });
    return {
      board,
      header,
      current: () => version === revision && !gate.hidden,
    };
  }

  function input(name, label, type, autocomplete, min, max) {
    const row = el("label", label);
    const value = el("input");
    Object.assign(value, {
      name,
      type,
      autocomplete,
      minLength: min,
      maxLength: max,
      required: true,
    });
    if (type === "text") {
      value.autocapitalize = "none";
      value.spellcheck = false;
    }
    row.append(value);
    return [row, value];
  }

  function credentials(next = "login") {
    mode = next;
    const register = next === "register";
    const { board, header, current } = mount(
      register ? "Создать аккаунт" : "Древние",
      register ? "register-screen" : "sign-in-screen",
    );
    header.prepend(art("assets/18686.png", "session-emblem"));
    const form = el("form");
    const [loginRow, login] = input(
      "login",
      "Логин",
      "text",
      "username",
      register ? 3 : 1,
      20,
    );
    login.value = activeLogin;
    const [passwordRow, password] = input(
      "password",
      "Пароль",
      "password",
      register ? "new-password" : "current-password",
      register ? 6 : 1,
      72,
    );
    const [confirmRow, confirm] = input(
      "confirm",
      "Повторите пароль",
      "password",
      "new-password",
      6,
      72,
    );
    form.append(loginRow, passwordRow);
    if (register) form.append(confirmRow);
    const note = el("p", "", "session-error");
    note.setAttribute("role", "alert");
    const submit = el(
      "button",
      register ? "Создать аккаунт" : "Войти",
      "gold primary",
    );
    submit.type = "submit";
    form.append(note, submit);
    form.addEventListener("submit", async (event) => {
      event.preventDefault();
      if (register && password.value !== confirm.value) {
        note.textContent = "Пароли должны совпадать.";
        confirm.focus();
        return;
      }
      activeLogin = login.value.trim();
      submit.disabled = true;
      note.textContent = "";
      try {
        const data = await game.request("session/" + next, {
          method: "POST",
          auth: false,
          body: {
            login: activeLogin,
            password: password.value,
            rememberWeb: true,
          },
        });
        if (!current()) return;
        form.reset();
        await game.resume(data);
      } catch (error) {
        if (current()) toast(error.message);
      } finally {
        submit.disabled = false;
      }
    });
    board.append(form);
    action(
      board,
      register ? "Уже есть аккаунт · Войти" : "Регистрация",
      () => credentials(register ? "login" : "register"),
      { className: "session-switch" },
    );
  }

  async function characters(switching = false) {
    if (!game.accountToken) {
      activeLogin = game.player?.username ?? activeLogin;
      leaveCharacter();
      return credentials();
    }
    if (switching)
      await game.request("session/characters/leave", {
        method: "POST",
        auth: "account",
      });
    leaveCharacter();
    const { board, header, current } = mount(
      "Выбор персонажа",
      "characters-screen",
    );
    action(header, "Выйти", game.logout);
    const data = await game.request("session/characters", { auth: "account" });
    if (!current()) return;
    game.accountLogin = data.login;
    const roster = el("div", null, "character-list");
    board.append(roster);
    for (const item of data.characters) {
      const button = action(
        roster,
        "",
        async () => {
          const selected = await game.request(
            "session/characters/" + item.id + "/select",
            { method: "POST", auth: "account" },
          );
          if (current()) await enter(selected);
        },
        { className: "character-choice" },
      );
      button.append(
        art("assets/c5014.png"),
        el("strong", item.username),
        el(
          "small",
          [item.continent || "Без поселения", "Ур. " + item.level].join(" · "),
        ),
      );
    }
    if (!data.characters.length)
      roster.append(
        el(
          "p",
          "Создайте первого персонажа, чтобы основать поселение.",
          "muted",
        ),
      );
    action(board, "Новый персонаж", create, {
      className: "gold",
      disabled: data.characters.length >= data.limit,
    });
  }

  async function create() {
    const { board, header, current } = mount(
      "Новый персонаж",
      "creation-screen",
    );
    action(header, "К персонажам", characters);
    const [nameRow, name] = input(
      "name",
      "Имя персонажа",
      "text",
      "off",
      3,
      20,
    );
    board.append(nameRow);
    const map = el("div");
    board.append(map);
    const continents = await game.request("game/continents", { auth: false });
    if (!current()) return;
    await atlas(
      map,
      continents.sort((a, b) => a.id - b.id),
      game.request,
      {
        settling: true,
        choose: (continent, city) => {
          name.value = name.value.trim();
          if (!name.reportValidity()) return;
          game.showPanel(
            cityName(city),
            (panel) => {
              action(
                panel,
                "Основать поселение",
                async () => {
                  const selected = await game.registeredCommand(
                    "character",
                    "session/characters",
                    {
                      name: name.value,
                      continentId: continent.id,
                      cityId: city.id,
                    },
                    "account",
                  );
                  if (current()) await enter(selected);
                },
                { className: "gold primary" },
              );
            },
            continent.name +
              " · I уровень · " +
              (city.capacity - city.settlementsCount) +
              " свободных мест",
          );
        },
      },
    );
  }

  return {
    credentials,
    characters,
    get mode() {
      return mode;
    },
  };
}
