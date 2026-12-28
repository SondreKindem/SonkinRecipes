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
export function pageIn(field) {
  if (!field.page) return null;
  const page = new DOMParser().parseFromString(field.page, 'text/html');
  for (const e of page.querySelectorAll('script, style, svg, iframe, noscript, link')) e.remove();
  for (const e of page.querySelectorAll('[style]')) e.removeAttribute('style');
  for (const e of page.querySelectorAll('[src^="data:"]')) e.removeAttribute('src');
  return page.documentElement.outerHTML;
}
