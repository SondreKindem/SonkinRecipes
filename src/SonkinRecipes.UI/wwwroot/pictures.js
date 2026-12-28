// Lets people paste a screenshot, or drop pictures anywhere on the page, instead of using the file field.
export function acceptPictures(area) {
  const input = area.querySelector('input[type=file]');
  const events = {
    paste: event => take(event, event.clipboardData),
    dragover: event => { if (event.dataTransfer.types.includes('Files')) event.preventDefault(); },
    drop: event => take(event, event.dataTransfer),
  };
  const heard = event => area.isConnected ? events[event.type](event) : Object.keys(events).forEach(name => document.removeEventListener(name, heard));
  // The file field takes what is dropped on it by itself.
  const take = (event, { files }) => {
    if (event.target === input && event.type === 'drop') return;
    if (files.length > 0 && event.type === 'drop') event.preventDefault();
    const pictures = [...files].filter(f => f.type.startsWith('image/'));
    if (pictures.length === 0 || input.disabled) return;
    event.preventDefault();
    const list = new DataTransfer();
    for (const file of pictures) list.items.add(file);
    input.files = list.files;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  };
  for (const name of Object.keys(events)) document.addEventListener(name, heard);
}

// Draws a frame on a picture. The chosen part is kept on the element, as fractions of the picture.
export function startCrop(area) {
  const image = area.querySelector('img'), frame = area.querySelector('span');
  let from = null;
  const at = event => {
    const box = image.getBoundingClientRect();
    const inside = value => Math.min(1, Math.max(0, value));
    return { x: inside((event.clientX - box.left) / box.width), y: inside((event.clientY - box.top) / box.height) };
  };
  const show = part => {
    area.chosen = part;
    for (const [side, value] of Object.entries({ left: part.x, top: part.y, width: part.width, height: part.height }))
      frame.style[side] = `${value * 100}%`;
  };
  show({ x: .1, y: .1, width: .8, height: .4 });
  area.addEventListener('pointerdown', event => {
    event.preventDefault();
    from = at(event);
    area.setPointerCapture(event.pointerId);
  });
  area.addEventListener('pointermove', event => {
    if (!from) return;
    const to = at(event);
    show({ x: Math.min(from.x, to.x), y: Math.min(from.y, to.y), width: Math.abs(to.x - from.x), height: Math.abs(to.y - from.y) });
  });
  for (const end of ['pointerup', 'pointercancel']) area.addEventListener(end, () => from = null);
}

// Shows a picture with a frame around all of it. The corners and sides can be dragged inwards, and the frame moved.
// Finishes when the picture has its size, since everything below it moves then.
export async function startCut(area, bytes) {
  const image = area.querySelector('img'), frame = area.querySelector('span');
  const address = URL.createObjectURL(new Blob([bytes], { type: 'image/jpeg' }));
  // The picture stays in memory for cutting, so the address is only needed once.
  const opened = new Promise(done => image.onload = image.onerror = () => { URL.revokeObjectURL(address); done(); });
  image.src = address;
  let box = { left: 0, top: 0, right: 1, bottom: 1 }, drag = null;
  const show = next => {
    box = next;
    area.chosen = { x: box.left, y: box.top, width: box.right - box.left, height: box.bottom - box.top };
    Object.assign(frame.style, { left: `${box.left * 100}%`, top: `${box.top * 100}%`, width: `${area.chosen.width * 100}%`, height: `${area.chosen.height * 100}%` });
  };
  show(box);
  const limit = (value, low, high) => Math.min(high, Math.max(low, value));
  area.onpointerdown = event => {
    const size = image.getBoundingClientRect();
    const x = event.clientX - size.left, y = event.clientY - size.top;
    // A fingertip is wide, but in a small frame both sides still have to be reachable.
    const near = (at, low, high) => {
      const reach = Math.min(32, (high - low) / 3);
      return at < low + reach ? 'low' : at > high - reach ? 'high' : null;
    };
    const across = near(x, box.left * size.width, box.right * size.width), down = near(y, box.top * size.height, box.bottom * size.height);
    event.preventDefault();
    drag = { x, y, size, box, sides: { left: across === 'low', right: across === 'high', top: down === 'low', bottom: down === 'high' } };
    area.setPointerCapture(event.pointerId);
  };
  area.onpointermove = event => {
    if (!drag) return;
    const { size, sides, box: from } = drag, least = { x: 40 / size.width, y: 40 / size.height };
    const dx = (event.clientX - size.left - drag.x) / size.width, dy = (event.clientY - size.top - drag.y) / size.height;
    if (Object.values(sides).some(Boolean)) {
      show({
        left: sides.left ? limit(from.left + dx, 0, from.right - least.x) : from.left,
        right: sides.right ? limit(from.right + dx, from.left + least.x, 1) : from.right,
        top: sides.top ? limit(from.top + dy, 0, from.bottom - least.y) : from.top,
        bottom: sides.bottom ? limit(from.bottom + dy, from.top + least.y, 1) : from.bottom,
      });
    } else {
      const mx = limit(dx, -from.left, 1 - from.right), my = limit(dy, -from.top, 1 - from.bottom);
      show({ left: from.left + mx, right: from.right + mx, top: from.top + my, bottom: from.bottom + my });
    }
  };
  area.onpointerup = area.onpointercancel = () => drag = null;
  await opened;
}

// The part inside the frame, or null when the picture can be used as it is.
export async function cut(area, longestSide) {
  const image = area.querySelector('img'), part = area.chosen;
  await image.decode();
  // Cutting holds up the screen, so what the page says about it has to be drawn first.
  await new Promise(done => setTimeout(done, 50));
  const whole = part.width > .995 && part.height > .995;
  return whole && Math.max(image.naturalWidth, image.naturalHeight) <= longestSide ? null : crop(area, longestSide);
}

// The chosen part as a JPEG, or null when it is too small to be meant.
export async function crop(area, longestSide) {
  const image = area.querySelector('img'), part = area.chosen;
  const width = part.width * image.naturalWidth, height = part.height * image.naturalHeight;
  if (width < 40 || height < 40) return null;
  const scale = Math.min(1, longestSide / Math.max(width, height));
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(width * scale);
  canvas.height = Math.round(height * scale);
  canvas.getContext('2d').drawImage(image, part.x * image.naturalWidth, part.y * image.naturalHeight, width, height, 0, 0, canvas.width, canvas.height);
  const blob = await new Promise(done => canvas.toBlob(done, 'image/jpeg', .9));
  return new Uint8Array(await blob.arrayBuffer());
}
