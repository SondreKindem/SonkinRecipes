// Opened this way, the browser keeps the keyboard inside the dialog and closes it on Escape.
export function open(dialog, button) {
    if (!button) return dialog.showModal();

    // Placed before it opens too, so that the page does not scroll when the dialog gets the focus.
    place(dialog, button);
    dialog.showModal();
    place(dialog, button);

    // Its content can change while it is open, and so can the size of the window.
    const observer = new ResizeObserver(() => dialog.open && dialog.isConnected ? place(dialog, button) : observer.disconnect());
    observer.observe(dialog);
    observer.observe(document.documentElement);

    // There is no close button on a wide screen, so browsers without closedby need this.
    if (!('closedBy' in dialog)) dialog.addEventListener('click', e => e.target === dialog && dialog.close());
}

// Under the button, or over it when there is only room there. app.css decides whether this is used.
function place(dialog, button) {
    const gap = 8, edge = 16;
    const { left, top, bottom } = button.getBoundingClientRect();
    const { offsetWidth: width, offsetHeight: height } = dialog;
    const over = bottom + gap + height > innerHeight && top - gap - height >= 0;
    const x = Math.max(edge, Math.min(left, document.documentElement.clientWidth - width - edge));
    const y = over ? top - gap - height : bottom + gap;
    dialog.style.setProperty('--x', `${x + scrollX}px`);
    dialog.style.setProperty('--y', `${y + scrollY}px`);
}
