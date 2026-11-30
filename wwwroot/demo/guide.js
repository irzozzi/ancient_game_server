import { action, el, gameIcon, heading, meter, supplyTiles } from "./ui.js?v=8";
import { goToRoom, roomNextStep } from "./estate.js?v=11";

export async function guide(game, root) {
  const { steps } = await game.request("estate/guide");
  root.classList.add("guide-scene");
  const header = heading(root, "Задания", "Обучение в поселении");
  action(header, "В поселение", () => game.open("estate"));
  const list = el("div", null, "guide-list");
  for (const step of steps) {
    const finished = step.current >= step.level;
    const card = el("article", null, "guide-task");
    card.classList.toggle("guide-ready", finished && !step.claimed);
    const picture = gameIcon(step.room === "kapishche" ? "manor" : "ledger");
    const detail = el("div", null, "guide-detail");
    detail.append(
      el("h3", step.name),
      el("p", step.tip),
      supplyTiles(step.reward),
    );
    const controls = el("div", null, "guide-progress");
    controls.append(
      el("strong", Math.min(step.current, step.level) + " / " + step.level),
      meter(step.current, step.level, step.name),
    );
    if (step.claimed) controls.append(el("small", "Награда получена"));
    else if (finished)
      action(
        controls,
        "Забрать",
        async () => {
          const reward = await game.command("guide-claim", step.id);
          await game.open("guide");
          game.showPanel("Награда", (panel) => {
            panel.append(supplyTiles(reward.data.reward));
            action(panel, "Продолжить", game.closePanel, { className: "gold" });
          });
        },
        { className: "gold" },
      );
    else
      action(
        controls,
        "Перейти",
        () => goToRoom(game, roomNextStep(game, step.room, step.level)),
        { className: "ornate-button" },
      );
    card.append(picture, detail, controls);
    list.append(card);
  }
  root.append(list);
}
