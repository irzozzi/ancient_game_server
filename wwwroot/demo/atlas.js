import { action, art, el, heading, selectOptions, toast } from "./ui.js?v=8";

const elements = {
  earth: "Земля",
  wind: "Ветер",
  fire: "Огонь",
  water: "Вода",
  void: "Центр мира",
};
const levels = ["", "I", "II", "III", "IV", "V"];
const angle = (x, z) => (Math.atan2(z, x) + 2 * Math.PI) % (2 * Math.PI);
const hexWidth = Math.sqrt(3);

function ring(radius) {
  const result = [];
  for (let q = -radius; q <= radius; q++) {
    for (let r = -radius; r <= radius; r++) {
      if (Math.max(Math.abs(q), Math.abs(r), Math.abs(q + r)) === radius)
        result.push({ x: hexWidth * (q + r / 2), y: 1.5 * r });
    }
  }
  return result.sort((a, b) => angle(a.x, a.y) - angle(b.x, b.y));
}

export const cityName = (city) => city.name || "Город " + city.id;

export async function atlas(
  root,
  continents,
  request,
  { settling, initialId, homeId, choose, back },
) {
  let version = 0;
  let continent = continents.find((entry) => entry.id === initialId);
  root.classList.add("atlas");
  const cards = () => {
    ++version;
    root.replaceChildren();
    const title = heading(root, "Континенты");
    if (back) action(title, "Назад", back);
    const list = el("div", null, "continent-cards");
    root.append(list);
    for (const entry of continents) {
      const locked = entry.isLocked || (settling && !entry.canSpawn);
      const card = action(list, "", () => cities(entry), {
        className: "continent-card",
        disabled: locked,
      });
      card.dataset.element = entry.element;
      const land = el("span", null, "continent-art elemental-land");
      land.dataset.element = entry.element;
      const text = el("span", null, "continent-details");
      text.append(
        el("small", elements[entry.element], "accent"),
        el("strong", entry.name),
        el("span", entry.description),
        el(
          "small",
          entry.isLocked
            ? "Закрыт · с ур. " + entry.levelRequirement
            : settling && !entry.canSpawn
              ? "Заполнен"
              : entry.players + " жителей",
        ),
      );
      card.append(land, text);
    }
  };

  async function cities(entry) {
    const stamp = ++version;
    continent = entry;
    root.replaceChildren();
    const title = heading(
      root,
      entry.name,
      settling ? "Выберите свободный город I уровня" : entry.description,
    );
    action(title, "Континенты", cards);
    const body = el("div", null, "atlas-cities");
    body.dataset.element = entry.element;
    root.append(body);
    const list = await request("game/cities?continentId=" + entry.id);
    if (stamp !== version) return;
    const scroll = el("div", null, "map-scroll");
    scroll.tabIndex = 0;
    scroll.setAttribute("aria-label", "Города " + entry.name);
    const board = el("div", null, "hex-board");
    const artLayer = el("div", null, "hex-art elemental-land");
    artLayer.dataset.element = entry.element;
    board.append(artLayer);
    scroll.append(board);
    body.append(scroll);
    const allowed = (city) =>
      !settling || (entry.canSpawn && city.level === 1 && city.canSettle);
    for (const level of [1, 2, 3, 4, 5]) {
      const tiles = ring(7 - level);
      list
        .filter((city) => city.level === level)
        .sort(
          (a, b) =>
            angle(a.centerX, a.centerZ) - angle(b.centerX, b.centerZ) ||
            a.id - b.id,
        )
        .forEach((city, i) => {
          if (!tiles[i]) return;
          const tile = tiles[i];
          const home = city.id === homeId;
          const label =
            cityName(city) +
            " · " +
            levels[level] +
            " уровень" +
            (home ? " · Ваш город" : "") +
            (settling && allowed(city)
              ? " · " + (city.capacity - city.settlementsCount) + " мест"
              : "");
          const cell = action(board, "", () => choose(continent, city), {
            className: "hex-city",
            disabled: !allowed(city),
          });
          cell.setAttribute("aria-label", label);
          cell.title = label;
          cell.dataset.level = level;
          cell.classList.toggle("settle", settling && allowed(city));
          cell.classList.toggle("home-city", home);
          cell.style.setProperty(
            "--x",
            50 + (tile.x / (hexWidth * 13 + 0.65)) * 100 + "%",
          );
          cell.style.setProperty("--y", 50 + (tile.y / 20.65) * 100 + "%");
          cell.append(
            home
              ? art("assets/626e7.png", "home-marker")
              : el("span", levels[level]),
          );
        });
    }
    const center = el("div", null, "map-center");
    center.append(
      art("assets/18686.png"),
      el("span", elements[entry.element] || entry.name),
    );
    board.append(center);
    const options = list
      .filter(allowed)
      .sort((a, b) => cityName(a).localeCompare(cityName(b), "ru"));
    const select = selectOptions(
      [
        ["", settling ? "Города I уровня" : "Перейти к городу"],
        ...options.map((city) => [city.id, cityName(city)]),
      ],
      "Список городов",
    );
    select.disabled = !options.length;
    select.onchange = () => {
      const city = options.find((item) => item.id === Number(select.value));
      if (city)
        Promise.resolve(choose(entry, city)).catch((error) =>
          toast(error.message),
        );
      select.value = "";
    };
    const tools = el("div", null, "map-tools");
    tools.append(select);
    const zoom = action(tools, "Увеличить", () => {
      const active = board.classList.toggle("zoomed");
      zoom.textContent = active ? "Уменьшить" : "Увеличить";
      zoom.setAttribute("aria-pressed", String(active));
    });
    body.append(tools);
  }

  if (continent) await cities(continent);
  else cards();
}
