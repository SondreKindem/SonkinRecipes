// Reads the text in pictures inside the browser. This follows the steps of PictureReader.cs and the RapidOcrNet
// package on the server, with the same models: find the lines, cut each one out, and read it.
import * as ort from './ort.wasm.min.mjs';

const longestSide = 2400, widen = 1.3, shortestSide = 736;
const textPixel = .3, lineScore = .5, grow = 1.6, textScore = .5;
const lineHeight = 48;

ort.env.wasm.numThreads = 1;
ort.env.wasm.wasmPaths = new URL('./', import.meta.url).href;

onmessage = async ({ data: { pictures, models } }) => {
  try {
    const get = async file => {
      const response = await fetch(models + file);
      if (!response.ok) throw new Error(`Could not download ${file}`);
      return response;
    };
    const [find, read, characters] = await Promise.all([
      get('PP-OCRv6_det_tiny.onnx').then(r => r.arrayBuffer()).then(b => ort.InferenceSession.create(b)),
      get('PP-OCRv6_rec_tiny.onnx').then(r => r.arrayBuffer()).then(b => ort.InferenceSession.create(b)),
      get('ppocrv6_tiny_dict.txt').then(r => r.text()).then(t => ['', ...t.replace(/\r?\n$/, '').split(/\r?\n/), ' ']),
    ]);
    const seen = [];
    for (const picture of pictures) seen.push(await readPicture(picture, find, read, characters));
    postMessage({ seen });
  } catch (error) {
    postMessage({ error: String(error?.message ?? error) });
  }
};

async function readPicture(file, find, read, characters) {
  const image = await createImageBitmap(new Blob([file]));
  const scale = Math.min(1, longestSide / Math.max(image.width, image.height));
  const width = Math.max(1, Math.floor(image.width * scale * widen)), height = Math.max(1, Math.floor(image.height * scale));
  const page = draw(image, width, height);
  image.close();
  sharpen(page);

  const lines = [];
  for (const box of await findLines(page, find)) {
    const { text, score, startScore } = await readLine(page, box, read, characters);
    if (text.trim() !== '' && score >= textScore)
      lines.push({ text: text.trim(), corners: box.map(p => ({ x: p.x / widen, y: p.y })), startScore });
  }
  return { width: width / widen, height, lines };
}

function draw(image, width, height) {
  const context = new OffscreenCanvas(width, height).getContext('2d', { willReadFrequently: true });
  context.fillStyle = '#fff';
  context.fillRect(0, 0, width, height);
  context.imageSmoothingQuality = 'high';
  context.drawImage(image, 0, 0, width, height);
  return context;
}

// Turns the picture grey and stretches its contrast. The lightest and darkest 2% are glare and shadow.
function sharpen(context) {
  const { width, height } = context.canvas;
  const image = context.getImageData(0, 0, width, height), data = image.data;
  const counts = new Uint32Array(256);
  for (let i = 0; i < data.length; i += 4) counts[data[i] = (data[i] * 299 + data[i + 1] * 587 + data[i + 2] * 114) / 1000 | 0]++;
  const edge = data.length / 4 / 50;
  let low = 0, high = 255;
  for (let sum = 0; low < 255 && (sum += counts[low]) <= edge;) low++;
  for (let sum = 0; high > 0 && (sum += counts[high]) <= edge;) high--;
  if (high <= low) [low, high] = [0, 255];
  for (let i = 0; i < data.length; i += 4) data[i] = data[i + 1] = data[i + 2] = (data[i] - low) * 255 / (high - low);
  context.putImageData(image, 0, 0);
}

// The models want the three colours one after the other, from -1 to 1. The picture is grey, so all three are alike.
function tensorOf(context) {
  const { width, height } = context.canvas;
  const pixels = context.getImageData(0, 0, width, height).data, size = width * height;
  const values = new Float32Array(size * 3);
  for (let i = 0; i < size; i++) values[i] = pixels[i * 4] / 127.5 - 1;
  values.copyWithin(size, 0, size);
  values.copyWithin(size * 2, 0, size);
  return new ort.Tensor('float32', values, [1, 3, height, width]);
}

async function run(model, input) {
  const output = (await model.run({ [model.inputNames[0]]: input }))[model.outputNames[0]];
  const result = { data: output.data, dims: output.dims };
  input.dispose();
  return result;
}

async function findLines(page, model) {
  const { width, height } = page.canvas;
  const scale = Math.max(1, shortestSide / Math.min(width, height));
  const side = value => Math.max(32, Math.round(value * scale / 32) * 32);
  const w = side(width), h = side(height);
  const { data } = await run(model, tensorOf(draw(page.canvas, w, h)));

  const boxes = [], visited = new Uint8Array(w * h), stack = [];
  for (let start = 0; start < data.length; start++) {
    if (visited[start] || data[start] <= textPixel) continue;
    // Follow one patch of text to all of its pixels, and keep the ends of each row of it.
    const rows = new Map();
    visited[start] = 1;
    stack.push(start);
    while (stack.length > 0) {
      const at = stack.pop(), x = at % w, y = (at - x) / w;
      const row = rows.get(y);
      if (!row) rows.set(y, [x, x]);
      else if (x < row[0]) row[0] = x;
      else if (x > row[1]) row[1] = x;
      for (let dy = -1; dy <= 1; dy++) {
        for (let dx = -1; dx <= 1; dx++) {
          const nx = x + dx, ny = y + dy, next = ny * w + nx;
          if (nx < 0 || ny < 0 || nx >= w || ny >= h || visited[next] || data[next] <= textPixel) continue;
          visited[next] = 1;
          stack.push(next);
        }
      }
    }
    const outline = hull([...rows].flatMap(([y, [left, right]]) => [{ x: left, y }, { x: right, y }]));
    const patch = smallestBox(outline);
    if (!patch || Math.min(patch.width, patch.height) < 3 || meanInside(data, w, outline) < lineScore) continue;

    // The model marks the core of each line, so the box has to grow to hold whole letters.
    const more = patch.width * patch.height * grow / (2 * (patch.width + patch.height));
    boxes.push(corners(patch, more).map(p => ({
      x: Math.min(width, Math.max(0, p.x * width / w)), y: Math.min(height, Math.max(0, p.y * height / h)),
    })));
  }
  return boxes;
}

function meanInside(data, width, outline) {
  const rows = outline.map(p => p.y), top = Math.min(...rows), bottom = Math.max(...rows);
  let sum = 0, count = 0;
  for (let y = top; y <= bottom; y++) {
    let left = Infinity, right = -Infinity;
    for (let i = 0; i < outline.length; i++) {
      const a = outline[i], b = outline[(i + 1) % outline.length];
      if (y < Math.min(a.y, b.y) || y > Math.max(a.y, b.y)) continue;
      const ends = a.y === b.y ? [a.x, b.x] : [a.x + (b.x - a.x) * (y - a.y) / (b.y - a.y)];
      left = Math.min(left, ...ends);
      right = Math.max(right, ...ends);
    }
    for (let x = Math.ceil(left); x <= right; x++, count++) sum += data[y * width + x];
  }
  return count === 0 ? 0 : sum / count;
}

function hull(points) {
  points.sort((a, b) => a.x - b.x || a.y - b.y);
  const half = list => {
    const kept = [];
    for (const p of list) {
      while (kept.length > 1) {
        const a = kept.at(-2), b = kept.at(-1);
        if ((b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x) > 0) break;
        kept.pop();
      }
      kept.push(p);
    }
    return kept.slice(0, -1);
  };
  return [...half(points), ...half(points.toReversed())];
}

// The smallest tilted box around a shape always lies along one of its sides.
function smallestBox(outline) {
  let best = null;
  for (let i = 0; i < outline.length; i++) {
    const a = outline[i], b = outline[(i + 1) % outline.length], length = Math.hypot(b.x - a.x, b.y - a.y);
    if (length === 0) continue;
    const u = { x: (b.x - a.x) / length, y: (b.y - a.y) / length };
    let left = Infinity, right = -Infinity, top = Infinity, bottom = -Infinity;
    for (const p of outline) {
      const along = p.x * u.x + p.y * u.y, across = p.y * u.x - p.x * u.y;
      left = Math.min(left, along); right = Math.max(right, along);
      top = Math.min(top, across); bottom = Math.max(bottom, across);
    }
    const width = right - left, height = bottom - top;
    if (!best || width * height < best.width * best.height) best = { u, left, top, width, height };
  }
  return best;
}

// The four corners, clockwise from the top left as the reader of the page sees it.
function corners({ u, left, top, width, height }, more) {
  const at = (along, across) => ({ x: along * u.x - across * u.y, y: along * u.y + across * u.x });
  const box = [at(left - more, top - more), at(left + width + more, top - more), at(left + width + more, top + height + more), at(left - more, top + height + more)];
  const byX = box.toSorted((a, b) => a.x - b.x);
  const [topLeft, bottomLeft] = byX.slice(0, 2).sort((a, b) => a.y - b.y), [topRight, bottomRight] = byX.slice(2).sort((a, b) => a.y - b.y);
  return [topLeft, topRight, bottomRight, bottomLeft];
}

async function readLine(page, [topLeft, topRight, , bottomLeft], model, characters) {
  let from = topLeft, along = topRight, down = bottomLeft;
  const distance = (a, b) => Math.hypot(b.x - a.x, b.y - a.y);
  // A box much taller than wide is a line that stands on its end.
  if (distance(from, down) >= distance(from, along) * 1.5) [from, along, down] = [topRight, { x: topRight.x + bottomLeft.x - topLeft.x, y: topRight.y + bottomLeft.y - topLeft.y }, topLeft];
  const w = Math.max(1, distance(from, along)), h = Math.max(1, distance(from, down));

  // Turn the line level, at the height the model was trained on.
  const width = Math.max(16, Math.ceil(lineHeight * w / h));
  const context = new OffscreenCanvas(width, lineHeight).getContext('2d', { willReadFrequently: true });
  context.imageSmoothingQuality = 'high';
  const ux = (along.x - from.x) / w, uy = (along.y - from.y) / w, vx = (down.x - from.x) / h, vy = (down.y - from.y) / h;
  const turn = ux * vy - uy * vx, sx = width / w, sy = lineHeight / h;
  context.setTransform(vy / turn * sx, -uy / turn * sy, -vx / turn * sx, ux / turn * sy,
    -(from.x * vy - from.y * vx) / turn * sx, -(from.y * ux - from.x * uy) / turn * sy);
  context.drawImage(page.canvas, 0, 0);

  // Each slice of the line has a score for every character. The same one twice in a row is one character, and 0 is none.
  const { data, dims: [, slices, choices] } = await run(model, tensorOf(context));
  const scores = [];
  let text = '', last = 0;
  for (let slice = 0; slice < slices; slice++) {
    let best = 0;
    const row = slice * choices;
    for (let c = 1; c < choices; c++) if (data[row + c] > data[row + best]) best = c;
    if (best !== 0 && best !== last) {
      text += characters[best] ?? '';
      scores.push(data[row + best]);
    }
    last = best;
  }
  const score = scores.reduce((sum, s) => sum + s, 0) / (scores.length || 1);
  return { text, score, startScore: scores.length ? Math.min(...scores.slice(0, 4)) : 0 };
}
