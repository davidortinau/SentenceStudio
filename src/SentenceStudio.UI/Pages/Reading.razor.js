// Reading.razor.js: the scrolling the Reading page cannot do from .NET.

const watchers = new WeakMap();
// Scrolls this module starts are not the learner's: they must not fold the player.
let autoScrollUntil = 0;

// Tells the page when the learner scrolls on through the text (true) or back, or reaches its
// top (false), so the player folds to its play button while they read on.
export function watchScrollDirection(container, dotNetRef) {
    if (!container || watchers.has(container)) return;
    let last = container.scrollTop;
    let towardEnd = false;
    const onScroll = () => {
        const top = container.scrollTop;
        const delta = top - last;
        last = top;
        if (Date.now() < autoScrollUntil) return;
        let next = towardEnd;
        if (top <= 0) next = false;
        else if (delta > 4) next = true;
        else if (delta < -4) next = false;
        if (next === towardEnd) return;
        towardEnd = next;
        dotNetRef.invokeMethodAsync('OnScrollDirectionChanged', towardEnd)
            .catch(e => console.error('[reading] scroll direction callback failed:', e));
    };
    container.addEventListener('scroll', onScroll, { passive: true });
    watchers.set(container, onScroll);
}

export function unwatchScrollDirection(container) {
    const onScroll = container && watchers.get(container);
    if (!onScroll) return;
    container.removeEventListener('scroll', onScroll);
    watchers.delete(container);
}

// Centres an element of the text in its scrolling container, or, when a sheet covers the bottom
// of the screen, in the part above it. Unless always is set, an element already in view stays.
export function reveal(container, id, sheetHeight, always) {
    const element = document.getElementById(id);
    if (!container || !element) return;
    const box = container.getBoundingClientRect();
    const rect = element.getBoundingClientRect();
    const visible = box.height - (sheetHeight || 0);
    if (!always && rect.top >= box.top && rect.bottom <= box.top + visible) return;
    const target = container.scrollTop + (rect.top - box.top) - Math.max(0, (visible - rect.height) / 2);
    autoScrollUntil = Date.now() + 900;
    container.scrollTo({ top: Math.max(0, target), behavior: 'smooth' });
}

// The height of the word sheet on a narrow screen; 0 when the panel is beside the text.
export function sheetHeight(panel) {
    if (!panel) return 0;
    const style = getComputedStyle(panel);
    return style.position === 'fixed' ? panel.getBoundingClientRect().height : 0;
}

// Plays one short clip (a word) on its own element, so the passage's loaded audio stays loaded.
let clip = null;
export async function playClip(base64Data, mimeType) {
    stopClip();
    const audio = new Audio('data:' + (mimeType || 'audio/mpeg') + ';base64,' + base64Data);
    clip = audio;
    await audio.play();
    return clip === audio;
}

export function stopClip() {
    if (!clip) return;
    clip.pause();
    clip = null;
}
