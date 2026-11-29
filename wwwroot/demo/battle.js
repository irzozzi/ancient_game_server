import {
  action,
  art,
  block,
  clock,
  count,
  el,
  gameIcon,
  heading,
  meter,
  figures,
  portrait,
} from "./ui.js?v=7";

const outcomes = {
  1: "Победа атакующих",
  2: "Победа защитников",
  3: "Ничья",
  4: "Обе стороны выбыли",
};
const npcArt = ["cd387", "e5b87", "cd387", "1920c", "e5b87"];
const classArt = {
  Воитель: "warrior",
  Охотник: "hunter",
  Чародей: "mage",
  Целитель: "healer",
};
const specificArt = {
  "heroes.hero.dubynya": "warrior",
  "heroes.hero.rusen": "guardian",
  "heroes.hero.usynya": "spear",
  "heroes.hero.sviatorus": "spear",
};
const reducedMotion = matchMedia("(prefers-reduced-motion: reduce)");
const deathThreshold = 0.000001;
const eventAmount = (amount) => (amount < 0.5 ? "<1" : count(amount));

export async function battle(game, root) {
  root.classList.add("battle-scene");
  const version = game.version;
  const state = await game.request("combat/my-state");
  const active =
    state.activeBattleIds ??
    (state.activeBattleId ? [state.activeBattleId] : []);
  let id = game.battleId || active[0];
  if (!id) {
    const history = await game.request("marches/my");
    id = history.find((entry) => entry.battleId)?.battleId;
  }
  if (!id) {
    heading(root, "Поле боя", "Отправьте отряд в поход для начала боя.");
    action(root, "Карта", () => game.open("map"), { className: "gold" });
    return;
  }

  const endpoint = "combat/battles/" + id;
  const initial = await game.request(endpoint);
  const campaign = initial.kind === "campaign";
  game.battleFrom = campaign ? "campaign" : "marches";
  const top = el("header", null, "battle-heading");
  const status = el("div", "Бой", "battle-status");
  const timer = el("output", "0:00", "battle-timer");
  top.append(status, timer);
  if (campaign)
    top.prepend(el("span", "Этап " + initial.targetId, "battle-stage-label"));
  const arena = el("div", null, "arena");
  const defense = el("div", null, "battle-side defenders");
  const attack = el("div", null, "battle-side attackers");
  const gap = el("div", null, "battle-divider");
  const logPanel = el("details", null, "battle-journal");
  logPanel.append(el("summary", "Журнал боя"));
  const log = el("ol", null, "combat-log");
  logPanel.append(log);
  arena.append(defense, gap, attack);
  const result = el("section", null, "battle-result ornate-panel");
  result.hidden = true;
  root.append(top, arena, result, logPanel);
  if (active.length > 1) {
    const fights = el("div", null, "actions other-battles");
    active.forEach((battleId, i) =>
      action(
        fights,
        "Бой " + (i + 1),
        () => {
          game.battleId = battleId;
          return game.open("battle", { reload: false });
        },
        { disabled: battleId === id },
      ),
    );
    root.append(fights);
  }

  let cursor = 0,
    wave = 1,
    done = false,
    replay = false,
    nextPoll = 0;
  let liveElapsed = 0,
    liveTimestamp = performance.now(),
    duration = 0;
  let playbackFrame = 0;
  const fighters = new Map();
  const stillCurrent = () => game.version === version && game.tab === "battle";

  function reset(timeline) {
    fighters.clear();
    for (const fighter of timeline.fighters) {
      const unit = el("div", null, "fighter");
      const skin = el("div", null, "fighter-skin");
      const sprite = fighter.templateId
        ? figures[fighter.templateId]
          ? portrait(fighter.templateId, fighter.name, true)
          : el(
              "span",
              null,
              "figure fallback-figure skin-" +
                (specificArt[fighter.templateId] ??
                  classArt[fighter.heroClass] ??
                  "warrior"),
            )
        : campaign
          ? el(
              "span",
              null,
              "figure fallback-figure skin-" +
                (fighter.heroClass === "Чародей"
                  ? "enemy-mage"
                  : fighter.heroClass === "Воитель"
                    ? fighter.position === 2
                      ? "raider"
                      : "spear"
                    : (classArt[fighter.heroClass] ?? "warrior")),
            )
          : art("assets/" + npcArt[fighter.position - 1] + ".png", "figure");
      sprite.classList.toggle(
        "roughly-left",
        sprite.classList.contains("fallback-figure") && fighter.side === 1,
      );
      sprite.setAttribute("aria-hidden", "true");
      if (sprite.classList.contains("figure")) unit.classList.add("has-figure");
      skin.append(sprite);
      const life = meter(
        fighter.health,
        fighter.maxHealth,
        "Здоровье " + fighter.name,
      );
      unit.append(skin, el("span", fighter.name, "fighter-name"), life);
      fighters.set(fighter.fighterId, {
        ...fighter,
        health: fighter.health,
        unit,
        skin,
        life,
        attackMotion: null,
        hitMotion: null,
      });
    }
    wave = 1;
    log.replaceChildren();
    placeUnits();
  }

  function placeUnits() {
    for (const [side, field, label] of [
      [2, defense, "Защита"],
      [1, attack, "Атака"],
    ]) {
      field.setAttribute("aria-label", label);
      const front = el("div", null, "formation-row front");
      const back = el("div", null, "formation-row back");
      field.replaceChildren(...(side === 2 ? [back, front] : [front, back]));
      for (const fighter of [...fighters.values()].sort(
        (a, b) => a.position - b.position,
      )) {
        if (fighter.side !== side || (side === 2 && fighter.wave !== wave))
          continue;
        (fighter.position <= 3 ? front : back).append(fighter.unit);
        updateLife(fighter);
      }
    }
    gap.textContent = wave > 1 ? "Волна " + wave : "";
  }

  function updateLife(fighter) {
    const remaining = fighter.health < deathThreshold ? 0 : fighter.health;
    fighter.life.value = remaining;
    fighter.unit.classList.toggle("fallen", !remaining);
    fighter.unit.title =
      fighter.name +
      " · " +
      count(remaining) +
      " / " +
      count(fighter.maxHealth) +
      " HP";
  }

  function messageFor(event) {
    if (event.dodged) return ["Уклонение", "dodged"];
    if (!event.appliedHealing && !event.appliedDamage)
      return ["Блок", "dodged"];
    if (event.appliedHealing > 0)
      return ["+" + eventAmount(event.appliedHealing), "healed"];
    return [
      "−" + eventAmount(event.appliedDamage),
      event.critical ? "critical" : event.effectId ? "skill" : "damaged",
    ];
  }

  function apply(events, animate) {
    if (!events.length) return;
    const lastWave = events.at(-1).wave || 1;
    if (lastWave !== wave) {
      wave = lastWave;
      placeUnits();
    }
    const changed = new Set(),
      effects = new Map();
    const records = [];
    for (const event of events) {
      const fighter = fighters.get(event.targetFighterId);
      const source = fighters.get(event.fighterId);
      if (!fighter) continue;
      const damage = event.appliedDamage || 0,
        healing = event.appliedHealing || 0;
      fighter.health = Math.max(
        0,
        Math.min(fighter.maxHealth, fighter.health - damage + healing),
      );
      changed.add(fighter);
      const [message, style] = messageFor(event);
      records.push([event.timeSeconds, fighter.name, message]);
      if (animate && (event.wave || 1) === wave && fighter.unit.isConnected) {
        effects.set(fighter, [message, style]);
        if (source && source !== fighter && source.unit.isConnected)
          swing(source, fighter);
      }
    }
    for (const fighter of changed) updateLife(fighter);
    for (const [fighter, [message, style]] of effects)
      impact(fighter, message, style);
    const items = records
      .slice(-18)
      .reverse()
      .map(([time, name, message]) =>
        el("li", clock(time) + " · " + name + " · " + message),
      );
    log.prepend(...items);
    while (log.children.length > 24) log.lastChild.remove();
  }

  function swing(fighter, target) {
    if (reducedMotion.matches) return;
    const from = fighter.unit.getBoundingClientRect(),
      to = target.unit.getBoundingClientRect();
    const dx = Math.sign(to.x - from.x) * 11,
      dy = Math.sign(to.y - from.y) * 20;
    fighter.attackMotion?.cancel();
    fighter.attackMotion = fighter.skin.animate(
      [
        { transform: "translate(0,0)" },
        {
          transform: "translate(" + dx + "px," + dy + "px) scale(1.13)",
          offset: 0.32,
        },
        { transform: "translate(0,0)" },
      ],
      { duration: 310, easing: "ease-out" },
    );
  }

  function impact(fighter, message, style) {
    fighter.unit.querySelector(".impact")?.remove();
    const tag = el("span", message, "impact " + style);
    fighter.unit.append(tag);
    if (!reducedMotion.matches) {
      fighter.hitMotion?.cancel();
      fighter.hitMotion = fighter.skin.animate(
        [
          { filter: "brightness(1)" },
          {
            filter:
              style === "healed"
                ? "brightness(1.7) saturate(1.5)"
                : "brightness(1.8) saturate(0.6)",
            offset: 0.26,
          },
          { filter: "brightness(1)" },
        ],
        { duration: 210 },
      );
    }
    setTimeout(() => tag.remove(), 710);
  }

  function finalHealth(details) {
    for (const state of details.result?.finalStates || []) {
      const fighter = fighters.get(state.fighterId);
      if (!fighter) continue;
      fighter.health = state.health;
      updateLife(fighter);
    }
  }

  async function showResult() {
    const details = await game.request(endpoint);
    if (!stillCurrent()) return;
    finalHealth(details);
    const outcome = details.cancelled
      ? "Бой прерван"
      : outcomes[details.result?.outcome] || "Бой завершён";
    result.hidden = false;
    result.replaceChildren(el("h3", outcome));
    const reward = details.reward;
    if (reward) {
      const spoils = el("div", null, "battle-reward");
      for (const [amount, file, label] of [
        [reward.platinum, "97f1c", "платины"],
        [reward.spirit, "74275", "духа"],
      ]) {
        if (amount) {
          const item = el("span");
          item.append(
            art("assets/" + file + ".png"),
            el("span", "+" + count(amount) + " " + label),
          );
          spoils.append(item);
        }
      }
      if (reward.badges) {
        const item = el("span");
        item.append(
          gameIcon("flag"),
          el("span", "+" + count(reward.badges) + " значков"),
        );
        spoils.append(item);
      }
      if (reward.experience)
        spoils.append(el("span", "+" + count(reward.experience) + " опыта"));
      result.append(spoils);
    }
    const controls = el("div", null, "actions");
    const play = async (speed) => {
      const timeline = await game.request(endpoint + "/timeline?cursor=0");
      if (!timeline.complete || !stillCurrent()) return;
      replay = true;
      result.hidden = true;
      status.textContent = "Повтор";
      cancelAnimationFrame(playbackFrame);
      reset(timeline);
      const started = performance.now();
      let position = 0;
      function frame(now) {
        if (!stillCurrent() || !root.isConnected) return;
        const seconds = Math.min(
          timeline.durationSeconds,
          ((now - started) / 1000) * speed,
        );
        timer.textContent = clock(Math.floor(seconds));
        const start = position;
        while (
          position < timeline.events.length &&
          timeline.events[position].timeSeconds <= seconds
        )
          position++;
        apply(timeline.events.slice(start, position), true);
        if (seconds < timeline.durationSeconds)
          playbackFrame = requestAnimationFrame(frame);
        else {
          replay = false;
          finalHealth(details);
          result.hidden = false;
          status.textContent = outcome;
        }
      }
      playbackFrame = requestAnimationFrame(frame);
    };
    action(controls, "Повтор боя", () => play(1), { className: "gold" });
    action(controls, "Повтор ×2", () => play(2));
    action(controls, "Повтор ×0,5", () => play(0.5));
    action(controls, campaign ? "К кампании" : "Походы", () =>
      game.open(campaign ? "campaign" : "marches"),
    );
    result.append(controls);
    status.textContent = outcome;
    done = true;
    if (game.replayRequested === id) {
      game.replayRequested = null;
      await play(1);
    }
  }

  async function read() {
    const timeline = await game.request(
      endpoint + "/timeline?cursor=" + cursor,
    );
    if (!stillCurrent()) return;
    if (!fighters.size) reset(timeline);
    apply(
      timeline.events,
      cursor > 0 || (root.isConnected && !timeline.complete),
    );
    cursor = timeline.cursor;
    liveElapsed = timeline.elapsedSeconds;
    liveTimestamp = performance.now();
    duration = timeline.durationSeconds;
    if (timeline.complete) {
      timer.textContent = clock(duration);
      await showResult();
    }
  }

  await read();
  function updateClock(now) {
    if (!stillCurrent()) return;
    if (root.isConnected && !done && !replay)
      timer.textContent = clock(
        Math.min(duration, liveElapsed + (now - liveTimestamp) / 1000),
      );
    if (!done) requestAnimationFrame(updateClock);
  }
  if (!done) requestAnimationFrame(updateClock);
  return () => {
    if (done || replay || !stillCurrent() || Date.now() < nextPoll) return;
    nextPoll = Date.now() + 900;
    return read();
  };
}
