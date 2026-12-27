// Starts the picture reader beside the page, so the page stays usable while it works.
export function read(pictures, models) {
  const worker = new Worker(new URL('./worker.js', import.meta.url), { type: 'module' });
  const work = new Promise((done, fail) => {
    worker.onmessage = event => event.data.error ? fail(new Error(event.data.error)) : done(JSON.stringify(event.data.seen));
    worker.onerror = event => fail(new Error(event.message || 'The picture reader could not start.'));
    // An old phone may never finish. The server reads the pictures then.
    setTimeout(() => fail(new Error('The picture reader took too long.')), 60000 + 30000 * pictures.length);
  });
  worker.postMessage({ pictures, models });
  // Letting go of the worker gives all of its memory back.
  return work.finally(() => worker.terminate());
}
