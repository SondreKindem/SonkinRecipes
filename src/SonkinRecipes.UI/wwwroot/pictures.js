// Lets people paste a screenshot straight into the file field on the page.
export function acceptPaste(area) {
  const input = area.querySelector('input[type=file]');
  const paste = event => {
    if (!area.isConnected) return document.removeEventListener('paste', paste);
    const files = [...event.clipboardData.files].filter(f => f.type.startsWith('image/'));
    if (files.length === 0) return;
    event.preventDefault();
    const list = new DataTransfer();
    for (const file of files) list.items.add(file);
    input.files = list.files;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  };
  document.addEventListener('paste', paste);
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
