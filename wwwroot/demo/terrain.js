const biomes = {
  earth: {
    light: "#647451",
    shade: "#393f33",
    track: "#9c9577",
    bank: "#738366",
    water: "#3c6362",
    foam: "#81aaaa",
    plants: [2, 0, 3, 4],
  },
  wind: {
    light: "#7e8061",
    shade: "#50594c",
    track: "#aa9a72",
    bank: "#77866b",
    water: "#607f87",
    foam: "#b2c8c0",
    plants: [0, 1, 3, 4],
  },
  fire: {
    light: "#795b4b",
    shade: "#463b39",
    track: "#b28466",
    bank: "#744c3d",
    water: "#864e3b",
    foam: "#e09a67",
    plants: [5, 4, 7],
  },
  water: {
    light: "#626e64",
    shade: "#3a4d48",
    track: "#879485",
    bank: "#596e68",
    water: "#416e84",
    foam: "#88b1c5",
    plants: [1, 0, 6, 4],
  },
  void: {
    light: "#736781",
    shade: "#403a52",
    track: "#9c8d9b",
    bank: "#74617d",
    water: "#5e5078",
    foam: "#a299c6",
    plants: [7, 1, 5, 4],
  },
};
const extent = 1792;
export const terrainSize = extent * 2;
const anchors = [
  [0, 0],
  [1, 0],
  [2, 0],
  [3, 0],
  [0, 1],
  [1, 1],
  [2, 1],
  [3, 1],
];

function randomFrom(seed) {
  let state = seed | 0;
  return () => {
    state ^= state << 13;
    state ^= state >>> 17;
    state ^= state << 5;
    return (state >>> 0) / 4294967296;
  };
}

function ground(ctx, palette, coordinates, random) {
  ctx.fillStyle = palette.shade;
  ctx.fillRect(-extent, -extent, extent * 2, extent * 2);
  for (let i = 0; i < 66; i++) {
    const x = random() * extent * 2 - extent;
    const y = random() * extent * 2 - extent;
    const radius = 190 + 430 * random();
    const moss = ctx.createRadialGradient(x, y, 8, x, y, radius);
    moss.addColorStop(0, palette.light);
    moss.addColorStop(1, "transparent");
    ctx.fillStyle = moss;
    ctx.globalAlpha = 0.48;
    ctx.fillRect(x - radius, y - radius, radius * 2, radius * 2);
  }
  ctx.globalAlpha = 1;
  const texture = document.createElement("canvas");
  texture.width = texture.height = 128;
  const paper = texture.getContext("2d");
  if (paper) {
    const grain = paper.createImageData(128, 128);
    for (let i = 0; i < grain.data.length; i += 4) {
      const light = random() > 0.54 ? 226 : 12;
      grain.data[i] = grain.data[i + 1] = grain.data[i + 2] = light;
      grain.data[i + 3] = Math.floor(random() * 41);
    }
    paper.putImageData(grain, 0, 0);
    const pattern = ctx.createPattern(texture, "repeat");
    if (pattern) {
      ctx.fillStyle = pattern;
      ctx.fillRect(-extent, -extent, extent * 2, extent * 2);
    }
  }
  ctx.lineCap = "round";
  const links = new Set();
  for (const town of coordinates) {
    // Link each town to its nearest neighbor. The clearing is wider at the gate.
    const distance = (point) =>
      (point.x - town.x) ** 2 + (point.y - town.y) ** 2;
    const other = coordinates
      .filter((point) => point !== town)
      .sort((a, b) => distance(a) - distance(b))[0];
    if (!other) continue;
    const key = [town.id, other.id].sort().join("-");
    if (links.has(key)) continue;
    links.add(key);
    ctx.beginPath();
    ctx.moveTo(town.x, town.y);
    ctx.quadraticCurveTo(
      (town.x + other.x) / 2 + 35,
      (town.y + other.y) / 2 - 26,
      other.x,
      other.y,
    );
    ctx.strokeStyle = palette.track;
    ctx.lineWidth = 15;
    ctx.globalAlpha = 0.22;
    ctx.stroke();
    ctx.lineWidth = 5;
    ctx.globalAlpha = 0.38;
    ctx.stroke();
  }
  ctx.globalAlpha = 1;
}

let sprites;
function vegetation() {
  if (!sprites) {
    const image = new Image();
    sprites = new Promise((resolve) => {
      image.onload = () => resolve(image);
      image.onerror = () => resolve(null);
      image.src = "assets/landscape-objects.webp";
    });
  }
  return sprites;
}

export function landscape(terrain, points, ratio, raster, onPaint) {
  const canvas = document.createElement("canvas");
  canvas.width = canvas.height = raster;
  const palette = biomes[terrain.continent.element] ?? biomes.earth;
  const context = canvas.getContext("2d");
  if (!context) return canvas;
  const seed = 815791 + terrain.centerId * 5791;
  const tone = randomFrom(seed);
  const factor = raster / terrainSize;
  context.setTransform(factor, 0, 0, factor, raster / 2, raster / 2);
  const towns = terrain.cities.map((city) => ({
    id: city.id,
    x: (city.centerX - terrain.centerX) * ratio,
    y: (city.centerZ - terrain.centerZ) * ratio,
  }));
  ground(context, palette, towns, tone);

  const stream = (y) =>
    196 + 105 * Math.sin(y / 215) + 68 * Math.sin(y / 451) - y * 0.26;
  const course = new Path2D();
  course.moveTo(stream(-extent), -extent);
  for (let y = -extent; y <= extent + 30; y += 25) course.lineTo(stream(y), y);
  context.lineCap = "round";
  context.lineJoin = "round";
  context.strokeStyle = palette.bank;
  context.lineWidth = 50;
  context.stroke(course);
  context.strokeStyle = palette.water;
  context.lineWidth = 35;
  context.stroke(course);
  context.strokeStyle = palette.foam;
  context.lineWidth = 2;
  context.globalAlpha = 0.3;
  context.stroke(course);
  context.globalAlpha = 1;

  const spaces = [...points].map((point) => ({
    x: point.x,
    y: point.y,
    radius: point.kind === "city" ? 66 : point.kind === "estate" ? 46 : 32,
  }));
  const details = randomFrom(seed + 7);
  const plants = [];
  // Trees form stands, with open ground between them and around mapped objects.
  for (let y = -extent + 32; y <= extent - 32; y += 86) {
    for (let x = -extent + 32; x <= extent - 32; x += 91) {
      const px = x + 68 * (details() - 0.5);
      const py = y + 51 * (details() - 0.5);
      const standing =
        Math.sin(px / 132 + py / 189) + 0.7 * Math.cos(py / 171 - px / 300);
      if (
        details() > 0.25 + 0.2 * standing ||
        Math.abs(px - stream(py)) < 26 ||
        spaces.some(
          (site) =>
            (px - site.x) ** 2 + (py - site.y) ** 2 < (site.radius + 20) ** 2,
        )
      )
        continue;
      const bank = Math.abs(px - stream(py)) < 64;
      const sprite = bank
        ? 6
        : palette.plants[Math.floor(details() * palette.plants.length)];
      const size = sprite <= 2 ? 85 + 48 * details() : 46 + 43 * details();
      plants.push({ px, py, sprite, size });
    }
  }

  vegetation().then((image) => {
    if (!image || !canvas.width) return;
    const width = image.width / 4;
    const height = image.height / 2;
    for (const { px, py, sprite, size } of plants.sort((a, b) => a.py - b.py)) {
      const [column, row] = anchors[sprite];
      context.drawImage(
        image,
        column * width,
        row * height,
        width,
        height,
        px - size / 2,
        py - size * 0.83,
        size,
        size,
      );
    }
    onPaint();
  });
  return canvas;
}
