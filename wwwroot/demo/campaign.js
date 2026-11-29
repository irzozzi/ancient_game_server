import {
  action,
  art,
  block,
  count,
  el,
  gameIcon,
  heading,
  selectOptions,
  toast,
} from "./ui.js?v=7";

export function openBattle(game, id, from = "campaign") {
  game.battleId = id;
  game.battleFrom = from;
  return game.open("battle", { reload: false });
}

export async function campaign(game, root) {
  root.classList.add("campaign-scene");
  const data = await game.request("campaign");
  const chapters = [...new Set(data.stages.map((stage) => stage.chapter))];
  const chapter =
    game.campaignChapter ??
    data.stages.find((stage) => stage.unlocked && !stage.cleared)?.chapter ??
    chapters.at(-1);
  const title = heading(
    root,
    "Кампания",
    data.stages.filter((stage) => stage.cleared).length +
      " / " +
      data.stages.length +
      " пройдено",
  );
  const picker = selectOptions(
    chapters.map((entry) => [entry, "Глава " + entry]),
    "Глава кампании",
  );
  picker.value = chapter;
  picker.onchange = () => {
    game.campaignChapter = Number(picker.value);
    game
      .open("campaign", { reload: false })
      .catch((error) => toast(error.message));
  };
  title.append(picker);
  if (data.activeBattleId)
    action(title, "Текущий бой", () => openBattle(game, data.activeBattleId), {
      className: "gold",
    });
  const trail = el("div", null, "campaign-trail");
  root.append(trail);
  const stages = data.stages.filter((stage) => stage.chapter === chapter);
  for (const stage of stages) {
    const step = el("article", null, "campaign-step");
    step.dataset.state = stage.cleared
      ? "cleared"
      : stage.unlocked
        ? "ready"
        : "locked";
    const button = action(
      step,
      "",
      () => stagePanel(game, stage, data.activeBattleId),
      { className: "campaign-stage", disabled: !stage.unlocked },
    );
    button.setAttribute(
      "aria-label",
      "Этап " +
        stage.id +
        " · " +
        (stage.cleared ? "пройден" : stage.unlocked ? "доступен" : "закрыт"),
    );
    const token = el("span", stage.cleared ? "✓" : stage.number, "stage-token");
    if (!stage.unlocked) token.append(art("assets/cd164.png"));
    button.append(
      token,
      el("strong", stage.id),
      el(
        "small",
        stage.cleared ? "Пройден" : stage.unlocked ? "Доступен" : "Закрыт",
      ),
    );
    trail.append(step);
  }
}

function stagePanel(game, stage, activeBattleId) {
  game.showPanel(
    "Этап " + stage.id,
    (panel) => {
      const info = block(
        panel,
        "Отряд противника",
        "Мощь " +
          count(stage.power) +
          " · уровни " +
          stage.minLevel +
          "–" +
          stage.maxLevel,
      );
      info.prepend(gameIcon("helmets"));
      if (stage.formation) info.append(el("p", stage.formation));
      if (!stage.cleared) {
        const spoils = block(panel, "Награда за первое прохождение");
        for (const [amount, icon, text] of [
          [stage.reward.platinum, art("assets/97f1c.png"), "платины"],
          [stage.reward.spirit, art("assets/74275.png"), "духа"],
          [stage.reward.badges, gameIcon("flag"), "значков развития"],
        ])
          if (amount) {
            const line = el("div", null, "reward-line");
            line.append(icon, el("span", count(amount) + " " + text));
            spoils.append(line);
          }
      }
      if (stage.battleId)
        action(panel, "Смотреть запись", () => {
          game.replayRequested = stage.battleId;
          return openBattle(game, stage.battleId);
        });
      if (activeBattleId) {
        action(
          panel,
          "Вернуться к текущему бою",
          () => openBattle(game, activeBattleId),
          { className: "gold" },
        );
        return;
      }
      const squads = game.squads
        .map((entry, i) => [entry, i + 1])
        .filter(([entry]) => entry.members.length);
      if (!squads.length) {
        action(panel, "Собрать отряд", () => game.open("heroes"), {
          className: "gold",
        });
        return;
      }
      const choice = selectOptions(
        squads.map(([entry, index]) => [
          entry.id,
          "Отряд " + index + " · " + entry.members.length + "/5",
        ]),
        "Отряд кампании",
      );
      panel.append(choice);
      action(
        panel,
        stage.cleared ? "Повторить сражение" : "Начать бой",
        async () => {
          const encounter = await game.registeredCommand(
            "campaign",
            "campaign/stages/" + stage.id + "/start",
            { squadId: choice.value },
          );
          game.campaignChapter = stage.chapter;
          await openBattle(game, encounter.id);
        },
        { className: "gold" },
      );
    },
    stage.cleared ? "Пройдено" : "Глава " + stage.chapter,
  );
}
