import {
  action,
  block,
  count,
  el,
  gameIcon,
  heading,
  selectOptions,
  toast,
} from "./ui.js?v=8";
import { atlas, cityName } from "./atlas.js?v=8";
import { landscape, terrainSize } from "./terrain.js?v=13";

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
const placement = (city, localX, localZ) => [
  city.centerX + (localX - 0.5) * 18,
  city.centerZ + (localZ - 0.5) * 18,
];
const types = {
  city: "Города",
  mine: "Шахты",
  camp: "Лагеря",
  dungeon: "Подземелья",
};

export async function worldAtlas(game, root) {
  const settling = !game.player.cityId;
  const continents = await game.request(
    "game/continents?playerId=" + encodeURIComponent(game.owner),
  );
  return atlas(
    root,
    continents.sort((a, b) => a.id - b.id),
    game.request,
    {
      settling,
      initialId: game.atlasContinentId ?? game.player.continentId,
      homeId: game.player.cityId,
      back: settling ? null : () => game.open("map", { reload: false }),
      choose: (continent, city) => {
        game.atlasContinentId = continent.id;
        if (!settling) return travelView(game, city.id);
        game.showPanel(
          cityName(city),
          (panel) => {
            action(
              panel,
              "Основать поселение",
              async () => {
                await game.request("game/spawn", {
                  method: "POST",
                  body: { cityId: city.id, continentId: continent.id },
                });
                await game.open("estate");
              },
              { className: "gold primary" },
            );
          },
          "I уровень · " +
            (city.capacity - city.settlementsCount) +
            " свободных мест",
        );
      },
    },
  );
}

export function travelView(game, cityId) {
  game.worldCityId = cityId;
  game.worldCamera = null;
  return game.open("map", { reload: false });
}

export async function world(game, root) {
  if (!game.player.cityId) return worldAtlas(game, root);
  const id = game.worldCityId ?? game.player.cityId;
  const version = game.version;
  let terrain;
  try {
    terrain = await game.request("terrain/" + id);
  } catch (error) {
    if (version !== game.version) return;
    const message = block(root, "Не удалось открыть карту");
    action(message, "Повторить", () => game.open("map"), { className: "gold" });
    toast(error.message);
    return;
  }
  if (version !== game.version) return;

  const compact = matchMedia("(max-width: 660px), (pointer: coarse)").matches;
  const home = terrain.cities.find((entry) => entry.id === game.player.cityId);
  const center = terrain.cities.find((entry) => entry.id === terrain.centerId);
  const ratio = 40;
  root.classList.add("overworld");
  root.dataset.element = terrain.continent.element;
  const field = el("div", null, "overworld-field");
  field.setAttribute("aria-label", "Открытый мир " + terrain.continent.name);
  const plane = el("div", null, "world-plane");
  const terrainView = el("div", null, "world-terrain");
  terrainView.setAttribute("aria-hidden", "true");
  const markers = el("div", null, "world-markers");
  plane.append(terrainView, markers);
  field.append(plane);
  const top = el("header", null, "world-hud");
  const where = el("div", null, "world-location");
  const coords = el("output");
  where.append(
    el("small", terrain.continent.name),
    el("strong", cityName(center)),
    coords,
  );
  top.append(where);
  const routes = el("div", null, "world-routes");
  action(routes, "Континенты", () => game.open("atlas", { reload: false }), {
    className: "world-control",
  });
  action(routes, "Походы", () => game.open("marches"), {
    className: "world-control",
  });
  top.append(routes);
  const bottom = el("div", null, "world-bottom");
  const filters = el("div", null, "world-filters");
  const kinds = new Set(Object.keys(types));
  for (const [kind, label] of Object.entries(types)) {
    const button = action(
      filters,
      label,
      () => {
        if (kinds.has(kind)) kinds.delete(kind);
        else kinds.add(kind);
        button.setAttribute("aria-pressed", String(kinds.has(kind)));
        renderedZoom = undefined;
        schedulePaint();
      },
      { className: "world-control" },
    );
    button.setAttribute("aria-pressed", "true");
  }
  const tools = el("div", null, "world-controls");
  const zoomIn = action(tools, "+", () => zoom(1.25), {
    className: "world-control",
  });
  zoomIn.setAttribute("aria-label", "Приблизить карту");
  const zoomOut = action(tools, "−", () => zoom(0.8), {
    className: "world-control",
  });
  zoomOut.setAttribute("aria-label", "Отдалить карту");
  action(tools, "Домой", () => travelView(game, game.player.cityId), {
    className: "world-control",
  });
  bottom.append(filters, tools);
  root.append(field, top, bottom);

  const own =
    id === game.player.cityId && home?.settlements.find((entry) => entry.own);
  const focus = own
    ? placement(home, own.localX, own.localZ)
    : [center.centerX, center.centerZ];
  const camera =
    game.worldCamera?.id === id
      ? game.worldCamera
      : {
          id,
          scale: compact ? 0.9 : 0.98,
        };
  if (!Number.isFinite(camera.x)) {
    camera.x = (terrain.centerX - focus[0]) * ratio * camera.scale;
    camera.y = (terrain.centerZ - focus[1]) * ratio * camera.scale;
  }
  game.worldCamera = camera;
  const tileCount = 8;
  const tilePixels = 256;
  const tileSize = terrainSize / tileCount;
  const terrainEdge = terrainSize / 2;
  const tiles = new Map();
  let terrainBitmap;
  let terrainChanged = false;
  let mountedBounds;
  let width = 0;
  let height = 0;
  let frame = 0;
  let groups = [];
  let renderedZoom;
  function removeTile(key, tile) {
    tile.remove();
    tile.width = tile.height = 0;
    tiles.delete(key);
  }

  function mountTerrain({ left, right, top, bottom }) {
    const firstColumn = Math.max(
      0,
      Math.floor((left + terrainEdge) / tileSize),
    );
    const lastColumn = Math.min(
      tileCount,
      Math.ceil((right + terrainEdge) / tileSize),
    );
    const firstRow = Math.max(0, Math.floor((top + terrainEdge) / tileSize));
    const lastRow = Math.min(
      tileCount,
      Math.ceil((bottom + terrainEdge) / tileSize),
    );
    for (const [key, tile] of tiles) {
      const column = key % tileCount;
      const row = Math.floor(key / tileCount);
      if (
        column < firstColumn ||
        column >= lastColumn ||
        row < firstRow ||
        row >= lastRow
      )
        removeTile(key, tile);
    }

    for (let row = firstRow; row < lastRow; row++) {
      for (let column = firstColumn; column < lastColumn; column++) {
        const key = row * tileCount + column;
        const previous = tiles.get(key);
        if (previous && !terrainChanged) continue;
        const tile = previous ?? el("canvas", null, "map-terrain");
        if (!previous) {
          tile.width = tile.height = tilePixels;
          tile.style.left = column * tileSize - terrainEdge + "px";
          tile.style.top = row * tileSize - terrainEdge + "px";
          tile.style.width = tile.style.height = tileSize + "px";
        }
        tile
          .getContext("2d")
          ?.drawImage(
            terrainBitmap,
            column * tilePixels,
            row * tilePixels,
            tilePixels,
            tilePixels,
            0,
            0,
            tilePixels,
            tilePixels,
          );
        if (!previous) {
          tiles.set(key, tile);
          terrainView.append(tile);
        }
      }
    }
    terrainChanged = false;
  }

  function paintFrame() {
    frame = 0;
    if (!field.isConnected || !width || !height) return;
    const { x, y, scale } = camera;
    plane.style.transform = `translate3d(${x}px, ${y}px, 0) scale(${scale})`;
    const zoomStep = Math.round(scale * 4);
    const regroup = renderedZoom !== zoomStep;
    if (regroup) groupMarkers(zoomStep);

    const left = (-width / 2 - x) / scale;
    const right = (width / 2 - x) / scale;
    const top = (-height / 2 - y) / scale;
    const bottom = (height / 2 - y) / scale;
    // Keep an extra band ready while the compositor moves the map.
    const edge = 48 / scale;
    if (
      regroup ||
      !mountedBounds ||
      left < mountedBounds.left + edge ||
      right > mountedBounds.right - edge ||
      top < mountedBounds.top + edge ||
      bottom > mountedBounds.bottom - edge
    ) {
      const buffer = 144 / scale;
      mountedBounds = {
        left: left - buffer,
        right: right + buffer,
        top: top - buffer,
        bottom: bottom + buffer,
      };
      mountMarkers(mountedBounds);
      mountTerrain(mountedBounds);
    } else if (terrainChanged) mountTerrain(mountedBounds);

    const position =
      "X:" +
      Math.round(terrain.centerX - camera.x / camera.scale / ratio) +
      "  Y:" +
      Math.round(terrain.centerZ - camera.y / camera.scale / ratio);
    if (coords.value !== position) coords.value = position;
  }

  function schedulePaint() {
    if (!frame) frame = requestAnimationFrame(paintFrame);
  }

  function zoom(factor, x = 0, y = 0) {
    const next = Math.min(1.75, Math.max(0.46, camera.scale * factor));
    camera.x = x - ((x - camera.x) * next) / camera.scale;
    camera.y = y - ((y - camera.y) * next) / camera.scale;
    camera.scale = next;
    schedulePaint();
  }

  const pointers = new Map();
  let pressed = null;
  let movedAt = -Infinity;
  let distance = 0;
  const gap = () => {
    const [a, b] = pointers.values();
    return Math.hypot(a.x - b.x, a.y - b.y);
  };
  field.addEventListener("pointerdown", (event) => {
    if (event.button !== 0 || pointers.size === 2) return;
    pointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
    if (pointers.size === 1) {
      movedAt = -Infinity;
      pressed = {
        x: event.clientX,
        y: event.clientY,
        cameraX: camera.x,
        cameraY: camera.y,
        moving: false,
      };
    } else {
      pressed.moving = true;
      distance = gap();
    }
  });
  field.addEventListener("pointermove", (event) => {
    const touch = pointers.get(event.pointerId);
    if (!touch || !pressed) return;
    touch.x = event.clientX;
    touch.y = event.clientY;
    if (pointers.size === 2) {
      pressed.moving = true;
      if (!field.hasPointerCapture(event.pointerId))
        field.setPointerCapture(event.pointerId);
      const current = gap();
      if (distance > 0) zoom(current / distance);
      distance = current;
    } else {
      const dx = event.clientX - pressed.x;
      const dy = event.clientY - pressed.y;
      if (!pressed.moving && Math.hypot(dx, dy) < 6) return;
      if (!field.hasPointerCapture(event.pointerId))
        field.setPointerCapture(event.pointerId);
      pressed.moving = true;
      const bound = 1560 * camera.scale;
      camera.x = Math.max(-bound, Math.min(bound, pressed.cameraX + dx));
      camera.y = Math.max(-bound, Math.min(bound, pressed.cameraY + dy));
      schedulePaint();
    }
    field.classList.add("panning");
    movedAt = performance.now();
  });
  function release(event) {
    if (!pointers.delete(event.pointerId)) return;
    if (pressed?.moving) movedAt = performance.now();
    const [remaining] = pointers.values();
    pressed = remaining
      ? { ...remaining, cameraX: camera.x, cameraY: camera.y, moving: true }
      : null;
    if (!pressed) field.classList.remove("panning");
  }
  for (const name of ["pointerup", "pointercancel"])
    field.addEventListener(name, release);
  field.addEventListener("lostpointercapture", (event) => {
    // Implicit touch capture can transfer here from a marker.
    if (event.target === field) release(event);
  });
  field.addEventListener("pointerleave", (event) => {
    if (
      event.target === field &&
      event.pointerType === "mouse" &&
      !field.hasPointerCapture(event.pointerId)
    )
      release(event);
  });
  field.addEventListener(
    "wheel",
    (event) => {
      event.preventDefault();
      const rect = field.getBoundingClientRect();
      zoom(
        event.deltaY < 0 ? 1.15 : 0.87,
        event.clientX - rect.left - rect.width / 2,
        event.clientY - rect.top - rect.height / 2,
      );
    },
    { passive: false },
  );
  field.tabIndex = 0;
  field.addEventListener("keydown", (event) => {
    const offset = {
      ArrowLeft: [80, 0],
      ArrowRight: [-80, 0],
      ArrowUp: [0, 80],
      ArrowDown: [0, -80],
    }[event.key];
    if (!offset || event.target !== field) return;
    event.preventDefault();
    camera.x += offset[0];
    camera.y += offset[1];
    schedulePaint();
  });

  const points = [];
  function marker(
    kind,
    icon,
    label,
    x,
    z,
    choose,
    available = true,
    ownPlace = false,
  ) {
    const size =
      kind === "city" ? 90 : ownPlace ? 70 : kind === "estate" ? 58 : 41;
    points.push({
      kind,
      icon,
      label,
      x: (x - terrain.centerX) * ratio,
      y: (z - terrain.centerZ) * ratio,
      choose,
      available,
      ownPlace,
      size,
    });
  }
  function groupMarkers(zoomStep) {
    renderedZoom = zoomStep;
    groups = [];
    const visible = points.filter((point) =>
      kinds.has(point.kind === "estate" ? "city" : point.kind),
    );
    const weight = { city: 4, estate: 3, dungeon: 2, mine: 1, camp: 0 };
    visible.sort(
      (a, b) =>
        Number(b.ownPlace) - Number(a.ownPlace) ||
        weight[b.kind] - weight[a.kind] ||
        Number(b.available) - Number(a.available) ||
        a.x ** 2 + a.y ** 2 - b.x ** 2 - b.y ** 2,
    );
    const spacing = 9 / (zoomStep / 4);
    for (const point of visible) {
      const touching = groups.find(({ anchor }) => {
        const margin = (anchor.size + point.size) / 2 + spacing;
        return (
          Math.abs(anchor.x - point.x) < margin &&
          Math.abs(anchor.y - point.y) < margin
        );
      });
      if (touching) touching.members.push(point);
      else groups.push({ anchor: point, members: [point] });
    }
    markers.replaceChildren();
  }

  function mountMarkers({ left, right, top, bottom }) {
    for (const group of groups) {
      const { anchor } = group;
      const margin = anchor.size + 48;
      if (
        anchor.x < left - margin ||
        anchor.x > right + margin ||
        anchor.y < top - margin ||
        anchor.y > bottom + margin
      ) {
        group.button?.remove();
        group.adjacent?.remove();
        continue;
      }

      if (!group.button) createGroupButtons(group);
      if (!group.button.parentNode) markers.append(group.button);
      if (group.adjacent && !group.adjacent.parentNode)
        markers.append(group.adjacent);
    }
  }

  function canChoose() {
    return game.version === version && performance.now() - movedAt > 230;
  }

  function createGroupButtons(group) {
    const { anchor, members } = group;
    const grouped = members.length > 1;
    const name =
      anchor.label + (grouped ? " · объектов рядом " + members.length : "");
    const button = action(
      markers,
      "",
      () => {
        if (!canChoose()) return;
        if (grouped && !anchor.ownPlace) return nearby(members);
        return anchor.choose();
      },
      { className: "world-marker marker-" + anchor.kind },
    );
    group.button = button;
    button.style.left = anchor.x + "px";
    button.style.top = anchor.y + "px";
    button.style.setProperty("--marker-size", anchor.size + "px");
    button.setAttribute("aria-label", anchor.ownPlace ? anchor.label : name);
    button.title = name;
    button.classList.toggle(
      "unavailable",
      !members.some((entry) => entry.available),
    );
    button.append(gameIcon(anchor.icon));
    if (
      anchor.ownPlace ||
      (anchor.kind === "city" && anchor.x === 0 && anchor.y === 0)
    )
      button.append(el("strong", anchor.label));
    if (grouped && !anchor.ownPlace)
      button.append(el("small", String(members.length), "world-cluster"));
    if (grouped && anchor.ownPlace) {
      group.adjacent = action(
        markers,
        "·" + (members.length - 1),
        () => {
          if (canChoose()) nearby(members.slice(1));
        },
        { className: "world-adjacent" },
      );
      group.adjacent.style.left = anchor.x + anchor.size / 2 + "px";
      group.adjacent.style.top = anchor.y + "px";
      group.adjacent.setAttribute("aria-label", "Объекты рядом с поселением");
    }
  }
  function nearby(members) {
    game.showPanel("Объекты рядом", (panel) => {
      const list = el("div", null, "map-locations");
      for (const entry of members) {
        const button = action(list, entry.label, entry.choose, {
          className: "ornate-button",
        });
        button.prepend(gameIcon(entry.icon));
      }
      panel.append(list);
    });
  }

  for (const city of terrain.cities) {
    marker("city", "city", cityName(city), city.centerX, city.centerZ, () =>
      locationPanel(game, city, "city", city, id),
    );
    for (const place of city.settlements) {
      const [x, z] = placement(city, place.localX, place.localZ);
      if (place.own)
        marker(
          "estate",
          "manor",
          "Ваше поселение",
          x,
          z,
          () => game.open("estate"),
          true,
          true,
        );
      else
        marker("estate", "manor", "Поселение", x, z, () =>
          locationPanel(game, city, "estate", place, id),
        );
    }
    for (const [kind, points, summary] of [
      [
        "mine",
        city.mines,
        (item) =>
          item.type === "spirit"
            ? ["spirit-mine", "Шахта духа", item.amount > 0]
            : ["mine", "Платиновая шахта", item.amount > 0],
      ],
      [
        "camp",
        city.camps,
        (item) => [
          "camp",
          (camps[item.mobType] ?? "Лагерь") + " · ур. " + item.level,
          item.available,
        ],
      ],
      [
        "dungeon",
        city.dungeons,
        (item) => [
          "dungeon",
          dungeons[item.dungeonType] ?? "Подземелье",
          item.available,
        ],
      ],
    ]) {
      for (const item of points) {
        const [icon, label, available] = summary(item);
        const [x, z] = placement(city, item.localX, item.localZ);
        marker(
          kind,
          icon,
          label,
          x,
          z,
          () => locationPanel(game, city, kind, item, id, label, icon),
          available,
        );
      }
    }
  }
  terrainBitmap = landscape(
    terrain,
    points,
    ratio,
    tileCount * tilePixels,
    () => {
      terrainChanged = true;
      schedulePaint();
    },
  );
  const resizeTerrain = new ResizeObserver(([entry]) => {
    if (field.isConnected) {
      ({ width, height } = entry.contentRect);
      mountedBounds = undefined;
      schedulePaint();
      return;
    }
    resizeTerrain.disconnect();
    cancelAnimationFrame(frame);
    terrainBitmap.width = terrainBitmap.height = 0;
    for (const [key, tile] of tiles) removeTile(key, tile);
  });
  resizeTerrain.observe(field);
  schedulePaint();
}

function locationPanel(
  game,
  city,
  kind,
  item,
  viewId,
  label = cityName(city),
  icon = "city",
) {
  game.showPanel(label, (panel) => {
    const detail =
      kind === "mine"
        ? count(item.amount) + " / " + count(item.maxAmount) + " в шахте"
        : kind === "dungeon"
          ? "Уровень " +
            item.level +
            " · доступ с уровня " +
            item.minPlayerLevel +
            (item.completedToday ? " · сегодня пройдено" : "")
          : kind === "camp" && !item.available
            ? "Лагерь восстанавливается"
            : ["Уровень " + city.level, city.buff].filter(Boolean).join(" · ");
    const info = block(panel, cityName(city), detail);
    info.prepend(gameIcon(icon));
    if (city.id !== viewId)
      action(info, "Исследовать окрестности", () => travelView(game, city.id));
    if (kind === "estate") return;
    const choices = game.squads.map((entry, i) => [
      entry.id,
      "Отряд " + (i + 1) + " · " + entry.members.length + "/5",
    ]);
    const squad = selectOptions(choices, "Отряд");
    const owned = game.squads.some((entry) => entry.members.length);
    const send = async () => {
      if (
        !game.squads.find((entry) => entry.id === squad.value)?.members.length
      )
        throw new Error("EMPTY_SQUAD");
      await game.march(squad.value, city.id, kind, String(item.id));
      await game.open("marches");
    };
    if (kind !== "city") {
      if (!owned) {
        action(info, "Собрать отряд", () => game.open("heroes"));
        return;
      }
      info.append(squad);
      action(
        info,
        {
          mine: "Начать добычу",
          camp: "Напасть",
          dungeon: "Отправить в подземелье",
        }[kind],
        send,
        {
          className: "gold",
          disabled: kind === "mine" ? item.amount <= 0 : !item.available,
        },
      );
      return;
    }
    const guild = game.estate?.guild;
    if (!guild || !owned) return;
    const own = city.castleOwnerGuildId === guild.id;
    if (own || guild.role !== "member") info.append(squad);
    if (own)
      action(info, "Подкрепление · назначить гарнизон", async () => {
        if (
          !game.squads.find((entry) => entry.id === squad.value)?.members.length
        )
          throw new Error("EMPTY_SQUAD");
        await game.request("cities/" + city.id + "/garrison", {
          method: "PUT",
          body: { squadId: squad.value },
        });
        toast("Гарнизон назначен");
      });
    else if (guild.role !== "member")
      action(info, "Начать осаду", send, { className: "gold" });
  });
}
