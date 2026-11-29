import {
  action,
  art,
  block,
  count,
  el,
  gameIcon,
  heading,
  portrait,
  selectOptions,
  toast,
} from "./ui.js?v=7";

const currencies = {
  platinum: "Платина",
  spiritEnergy: "Энергия духа",
  donationCoins: "Златники",
};
const images = {
  platinum: "97f1c",
  spiritEnergy: "74275",
  donationCoins: "93112",
};
const rarity = {
  1: "Зелёный",
  2: "Синий",
  3: "Фиолетовый",
  4: "Золотой",
  5: "Красный",
};
const bookName = {
  ordinary: "Обычный",
  myth: "Мифический",
  divine: "Божественный",
};
const balance = (game, item) =>
  game.estate.inventory.find((entry) => entry.item === item)?.amount ?? 0;

function offerArt(item) {
  if (item.startsWith("summon-book:"))
    return gameIcon("book-" + item.split(":")[1]);
  if (item === "platinum") return art("assets/97f1c.png");
  if (item === "spirit") return art("assets/74275.png");
  return gameIcon(item === "badge" ? "flag" : "ledger");
}

function tabs(root, options, current, change) {
  const bar = el("nav", null, "subnav");
  for (const [id, text] of options) {
    const button = action(bar, text, () => change(id));
    if (id === current) button.setAttribute("aria-current", "page");
  }
  root.append(bar);
}

export async function market(game, root) {
  root.classList.add("market-scene");
  const title = heading(root, "Магазин");
  action(title, "Схрон", () => game.open("stash"));
  const data = await game.request("estate/market");
  const category = game.marketCategory ?? "resources";
  tabs(
    root,
    [
      ["resources", "Ресурсы"],
      ["summon", "Книги призыва"],
      ["boost", "Ускорения"],
      ["development", "Развитие"],
    ],
    category,
    (value) => {
      game.marketCategory = value;
      return game.open("market", { reload: false });
    },
  );
  const shelf = el("div", null, "market-grid");
  root.append(shelf);
  for (const offer of data.offers.filter(
    (item) => item.category === category,
  )) {
    const card = el("article", null, "market-card");
    const picture = el("div", null, "market-picture");
    picture.append(offerArt(offer.item));
    card.append(
      picture,
      el("h3", offer.name),
      el("p", count(offer.amount) + " шт.", "muted"),
    );
    action(
      card,
      count(offer.price) +
        (offer.currency === "platinum" ? " платины" : " златников"),
      () => buy(game, offer, data),
      { className: "gold" },
    );
    shelf.append(card);
  }
}

function buy(game, offer, data) {
  game.showPanel(offer.name, (panel) => {
    const section = block(panel, "Количество");
    section.prepend(offerArt(offer.item));
    const quantity = selectOptions(
      Array.from({ length: 10 }, (_, i) => [
        i + 1,
        count((i + 1) * offer.amount) + " шт.",
      ]),
      "Количество",
    );
    const funds =
      offer.currency === "platinum"
        ? game.estate.wallet.platinum
        : game.estate.wallet.donationCoins;
    const currency = offer.currency === "platinum" ? "платины" : "златников";
    const price = el("p");
    const buyButton = action(
      section,
      "Купить",
      async () => {
        const response = await game.command(
          "market-buy",
          offer.id,
          quantity.value,
        );
        await game.open("market", { keepScroll: true });
        toast("Получено " + count(response.data.amount) + " шт.");
      },
      { className: "gold" },
    );
    section.append(quantity, price, buyButton);
    function update() {
      const cost = Number(quantity.value) * offer.price;
      price.textContent =
        "Цена " + count(cost) + " " + currency + " · доступно " + count(funds);
      buyButton.disabled = cost > funds;
    }
    quantity.onchange = update;
    update();
    const book = data.summons.find((entry) => entry.item === offer.item);
    if (book) section.append(el("p", odds(book), "muted"));
  });
}

function odds(book) {
  return book.odds
    .map(
      (entry) => rarity[entry.rarity] + " " + count(entry.weight / 100) + "%",
    )
    .join(" · ");
}

export async function summoning(game) {
  const data = await game.request("estate/market");
  game.showPanel("Призыв за книги", (panel) => {
    const list = el("div", null, "summon-list");
    panel.append(list);
    for (const book of data.summons) {
      const amount = balance(game, book.item);
      const card = block(list, bookName[book.id] ?? book.name, odds(book));
      card.classList.add("summon-card");
      card.prepend(offerArt(book.item));
      card.append(el("p", "Книг в схроне " + count(amount)));
      action(
        card,
        "Призвать · 1 книга",
        async () => {
          const { data: result } = await game.command(
            "hero-summon",
            "",
            book.id,
          );
          game.selectedHeroId = result.heroId;
          await game.open("heroes", { keepScroll: true });
          const template = game.heroCatalog.templates.find(
            (entry) => entry.id === result.templateId,
          );
          game.showPanel(
            result.duplicate ? "Фрагменты героя" : "Новый герой",
            (content) => {
              const reveal = block(
                content,
                template?.name ?? "Герой",
                result.duplicate
                  ? "+" + count(result.fragments) + " фрагментов"
                  : rarity[result.rarity],
              );
              reveal.classList.add("summon-reveal");
              reveal.prepend(
                portrait(result.templateId, template?.name ?? "", true),
              );
              action(reveal, "К призыву", () => summoning(game), {
                className: "gold",
              });
            },
          );
        },
        { className: "gold", disabled: amount < 1 },
      );
      if (!amount)
        action(card, "Книги в магазине", () => {
          game.marketCategory = "summon";
          return game.open("market");
        });
    }
  });
}

export async function stash(game, root) {
  root.classList.add("stash-scene");
  const title = heading(root, "Схрон");
  action(title, "Магазин", () => game.open("market"));
  const category = game.stashCategory ?? "resources";
  tabs(
    root,
    [
      ["resources", "Ресурсы"],
      ["books", "Книги"],
      ["boosts", "Ускорения"],
      ["heroes", "Развитие"],
      ["equipment", "Снаряжение"],
    ],
    category,
    (value) => {
      game.stashCategory = value;
      return game.open("stash", { reload: false });
    },
  );
  const list = el("div", null, "stash-list");
  root.append(list);
  const row = (name, amount, icon) => {
    const item = el("article", null, "stash-row");
    item.append(
      icon,
      el("strong", name),
      el("span", typeof amount === "number" ? count(amount) : amount, "accent"),
    );
    list.append(item);
    return item;
  };
  if (category === "resources") {
    for (const key of Object.keys(currencies))
      row(
        currencies[key],
        game.estate.wallet[key],
        art("assets/" + images[key] + ".png"),
      );
  } else if (category === "books" || category === "boosts") {
    const data = await game.request("estate/market");
    const offers = data.offers.filter(
      (offer) => offer.category === (category === "books" ? "summon" : "boost"),
    );
    for (const offer of offers)
      row(offer.name, balance(game, offer.item), offerArt(offer.item));
    if (category === "books")
      action(root, "К призыву", () => summoning(game), {
        className: "gold stash-action",
      });
  } else if (category === "heroes") {
    const { wallet, fragments } = await game.request(
      "heroes/development-wallet",
    );
    row("Значки развития", wallet?.badges ?? 0, gameIcon("flag"));
    for (let tier = 1; tier <= 6; tier++)
      row(
        "Осколки · ступень " + tier,
        wallet?.["shardsTier" + tier] ?? 0,
        gameIcon("chest"),
      );
    const special = { myth: "Мифические", divine: "Божественные" };
    for (const item of game.estate.inventory.filter(
      (entry) => entry.item.startsWith("shards:") && entry.amount > 0,
    )) {
      const [, kind, tier] = item.item.split(":");
      row(
        (special[kind] ?? "Особые") + " осколки · ступень " + tier,
        item.amount,
        gameIcon("chest"),
      );
    }
    for (const fragment of fragments.filter((entry) => entry.amount > 0)) {
      const hero = game.heroes.find((entry) => entry.id === fragment.heroId);
      const template = game.heroCatalog.templates.find(
        (entry) => entry.id === hero?.templateId,
      );
      row(
        "Фрагменты · " + (template?.name ?? "Герой"),
        fragment.amount,
        portrait(template?.id, template?.name),
      );
    }
  } else {
    const equipment = game.estate.equipment ?? [];
    for (const item of equipment) {
      const name =
        {
          weapon: "Оружие",
          armor: "Доспех",
          amulet: "Амулет",
          helmet: "Шлем",
          boots: "Сапоги",
          ring: "Кольцо",
        }[item.slot] ?? item.slot;
      row(name || "Предмет", "Ур. " + item.level, gameIcon("helmets"));
    }
    if (!equipment.length)
      list.append(el("p", "Снаряжения пока нет.", "muted"));
    for (const blessing of game.estate.inventory.filter(
      (entry) => entry.item.startsWith("faith-blessing:") && entry.amount > 0,
    )) {
      const hero = game.heroes.find(
        (entry) => entry.id === blessing.item.split(":")[1],
      );
      const template = game.heroCatalog.templates.find(
        (entry) => entry.id === hero?.templateId,
      );
      row(
        "Благословение · " + (template?.name ?? "Герой"),
        "Ур. " + blessing.amount,
        portrait(template?.id, template?.name),
      );
    }
  }
}
