// Keeps the focus somewhere sensible for people who use a keyboard, a remote or a screen reader.
// Browsers drop it when the focused button is turned off or goes away, which happens all the time here.

const actions = 'button:not(:disabled), a[href], summary, input:is([type=checkbox], [type=radio], [type=file]):not(:disabled)';
const openers = new WeakMap();

// What had the focus last, and which place it had among the buttons of everything around it.
let last = null;
// A new page has been opened, but what it shows may not have been loaded yet.
let arriving = false;
let usesKeys = false;

const actionsIn = box => [...box.querySelectorAll(actions)].filter(e => e.checkVisibility());

function remember(element) {
  const around = [];
  for (let box = element.parentElement; box && box !== document.body; box = box.parentElement) {
    const before = actionsIn(box).filter(e => e.compareDocumentPosition(element) & Node.DOCUMENT_POSITION_FOLLOWING);
    around.push({ box, index: before.length });
  }
  return { element, around, dialog: element.closest('dialog') };
}

function focus(element, preventScroll = !usesKeys) {
  if (element.tabIndex < 0) element.tabIndex = -1;
  element.focus({ preventScroll });
}

function settle() {
  if (arriving) {
    const title = document.querySelector('main h1');
    if (!title) return;
    arriving = false;
    return focus(title, true);
  }
  const { activeElement } = document;
  if (!last || (activeElement && activeElement !== document.body)) return;

  const { element, around, dialog } = last;
  if (dialog && !(dialog.isConnected && dialog.open)) {
    last = openers.get(dialog) ?? null;
    return settle();
  }
  if (element.isConnected) {
    // While something is being saved its buttons are off, and this runs again when they are back.
    if (!element.disabled && element.checkVisibility()) focus(element);
    return;
  }
  const { box, index } = around.find(({ box }) => box.isConnected) ?? {};
  if (!box || box.matches('main, .app') || element.matches('h1')) {
    arriving = true;
    return settle();
  }
  const left = actionsIn(box);
  focus(left[Math.min(index, left.length - 1)] ?? box);
}

const wrongField = () => document.querySelector('main [aria-invalid=true]');

function showWrong() {
  const field = wrongField();
  if (!field) return;
  const details = field.closest('details');
  if (details) details.open = true;
  field.focus();
}

document.addEventListener('focusin', ({ target }) => {
  const now = remember(target);
  if (now.dialog && !openers.has(now.dialog)) openers.set(now.dialog, last);
  last = now;
});
document.addEventListener('keydown', () => {
  usesKeys = true;
  arriving = false;
}, true);
document.addEventListener('pointerdown', ({ target }) => {
  usesKeys = arriving = false;
  // Whoever presses somewhere else has left on purpose.
  if (!document.activeElement?.contains(target) || document.activeElement === document.body) last = null;
}, true);
document.addEventListener('click', ({ target }) => {
  if (target.closest?.('.skip')) focus(document.querySelector('main h1') ?? document.querySelector('main'), false);
});
// The mark is already there when the same mistake is sent twice.
document.addEventListener('submit', showWrong, true);

new MutationObserver(changes => {
  if (changes.some(c => c.attributeName === 'aria-invalid' && c.target === wrongField())) showWrong();
  else settle();
}).observe(document.body, { subtree: true, childList: true, attributeFilter: ['disabled', 'aria-invalid'] });

/** Moves the focus to the title of a page that was just opened, as soon as it is there. */
export function arrive() {
  arriving = true;
  settle();
}
