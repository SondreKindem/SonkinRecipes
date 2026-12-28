// A text field only takes the words of what is pasted. The headings and lists that came along are kept beside them,
// because they tell which lines are ingredients.
export function keepPage(field) {
  if (field.keeps) return;
  field.keeps = true;
  field.addEventListener('paste', event => {
    // Pasting into words that are already there makes a mix that only the words can describe.
    field.page = field.value.trim() === '' ? event.clipboardData.getData('text/html') : '';
    field.pasting = true;
  });
  field.addEventListener('input', () => {
    if (!field.pasting) field.page = '';
    field.pasting = false;
  });
}

// The copied page without its looks, which can be most of it. Null when there were only words.
export const pageIn = field => field.page ? withoutLooks(field.page) : null;

function withoutLooks(html) {
  const page = new DOMParser().parseFromString(html, 'text/html');
  // Many sites describe the recipe in a script for search engines, which is the best part to read.
  for (const e of page.querySelectorAll('script:not([type="application/ld+json" i]), style, svg, iframe, noscript, link')) e.remove();
  for (const e of page.querySelectorAll('[style]')) e.removeAttribute('style');
  for (const e of page.querySelectorAll('[src^="data:"]')) e.removeAttribute('src');
  return page.documentElement.outerHTML;
}

// Asks the window that opened this one for its page. The bookmark there answers. Null when nothing does, because some
// sites cut the tie between the two windows.
export function pageFromOpener(seconds) {
  return new Promise(done => {
    const from = window.opener;
    if (!from) return done(null);
    const finish = page => {
      clearInterval(asking);
      clearTimeout(waiting);
      removeEventListener('message', hear);
      done(page);
    };
    const hear = ({ source, origin, data }) => {
      // A page can only be handed over by the site that it is from.
      if (source !== from || typeof data?.html !== 'string' || !URL.canParse(data.address) || new URL(data.address).origin !== origin) return;
      finish({ url: data.address, html: withoutLooks(data.html) });
    };
    addEventListener('message', hear);
    const ask = () => from.postMessage('sonkin-recipes-ready', '*');
    const asking = setInterval(ask, 500), waiting = setTimeout(() => finish(null), seconds * 1000);
    ask();
  });
}
