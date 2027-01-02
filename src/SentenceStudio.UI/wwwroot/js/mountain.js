// Draws the mountain (MountainPicture.razor) and follows the finger on it. .NET sends each word's place and
// kind once; what is lit, the lens and a drag need nothing more from it than a few numbers.
import { LENS_RADIUS, circlePath, lensFor, pick } from './mountain-picking.js';

const SVG = 'http://www.w3.org/2000/svg';
const MOVED = 6;
const RESIZED_AFTER = 180;
let pictures = 0;
const KEYS = { ArrowRight: 'next', ArrowUp: 'next', ArrowLeft: 'previous', ArrowDown: 'previous', Home: 'first', End: 'last' };

const element = (name, attributes) => {
    const made = document.createElementNS(SVG, name);
    for (const [key, value] of Object.entries(attributes)) made.setAttribute(key, value);
    return made;
};

/** A ring has a line, a dot is filled. */
const inked = line => ({ fill: line > 0 ? 'none' : 'currentColor', stroke: line > 0 ? 'currentColor' : 'none', 'stroke-width': line });

/** One path for each kind of word, in its colour. */
function paint(layer, words, points, radius, line, opacity, old) {
    const path = old ?? element('path', {});
    if (path.radius !== radius || !old) {
        path.setAttribute('d', circlePath(points, words, radius));
        path.radius = radius;
    }
    path.style.color = `var(--ss-source-${layer.color})`;
    for (const [key, value] of Object.entries(inked(line))) path.setAttribute(key, value);
    path.style.opacity = opacity;
    return path;
}

class Picture {
    constructor(stage, dotnet, touchable) {
        this.stage = stage;
        this.dotnet = dotnet;
        this.dots = element('svg', { class: 'mountain-dots', 'aria-hidden': 'true', preserveAspectRatio: 'xMidYMax meet' });
        this.over = element('svg', { class: 'mountain-over', 'aria-hidden': 'true', preserveAspectRatio: 'xMidYMax meet' });
        stage.append(this.dots, this.over);
        this.rim = `mountain-rim-${++pictures}`;
        this.points = new Float32Array();
        this.picked = -1;
        this.lens = null;
        this.size = { width: 0, height: 0 };
        this.sizes = new ResizeObserver(() => this.resized());
        this.sizes.observe(stage);
        if (!touchable) return;
        this.listeners = new AbortController();
        for (const [name, handle] of Object.entries({
            pointerdown: this.down, pointermove: this.move, pointerup: this.up, pointercancel: this.cancel, keydown: this.key
        }))
            stage.addEventListener(name, handle.bind(this), { signal: this.listeners.signal });
    }

    /** The first size is told at once, a changed one when it has settled. Hidden is no size. */
    resized() {
        const width = this.stage.clientWidth;
        const height = this.stage.clientHeight;
        if (width < 1 || height < 1 || (width === this.size.width && height === this.size.height)) return;
        const first = this.size.width === 0;
        this.size = { width, height };
        clearTimeout(this.settles);
        this.settles = setTimeout(() => this.tell('Resized', width, height), first ? 0 : RESIZED_AFTER);
    }

    show(points, kinds, spacing, width, height, layers, over) {
        this.filling = null;
        // A view of the bytes needs them aligned to four, so they are copied.
        this.points = new Float32Array(points.slice().buffer);
        this.kinds = kinds.slice();
        this.spacing = spacing;
        this.width = width;
        this.height = height;
        this.words = layers.map(() => []);
        this.kinds.forEach((kind, at) => this.words[kind].push(at));
        this.paths = null;
        for (const svg of [this.dots, this.over]) svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
        this.style(layers, over);
    }

    /** Other words are lit: the same places, sorted anew. */
    sort(kinds, layers, over) {
        if (this.filling) this.filling.ended = true;
        this.kinds = kinds.slice();
        this.words = layers.map(() => []);
        this.kinds.forEach((kind, at) => this.words[kind].push(at));
        this.paths = null;
        this.style(layers, over);
    }

    /** Marks and known words come in one after another where they stand, and then all is drawn as it is; with Reduce Motion at once. */
    async fill(steps, each, kinds, over, run) {
        const filling = this.filling = {};
        const last = kinds.slice();
        if (!matchMedia('(prefers-reduced-motion: reduce)').matches) {
            await new Promise(done => setTimeout(done, 500));
            for (const { color, x, y, radius, line } of steps) {
                if (this.gone || this.filling !== filling) return;
                if (filling.ended) break;
                const dot = element('circle', { cx: x, cy: y, r: radius, ...inked(line) });
                dot.style.color = `var(--ss-source-${color})`;
                dot.style.transformOrigin = `${x}px ${y}px`;
                this.dots.append(dot);
                dot.animate([{ transform: 'scale(0)' }, { transform: 'scale(1.25)', offset: 0.7 }, { transform: 'scale(1)' }], { duration: each * 1.5, easing: 'ease-out' });
                await new Promise(done => setTimeout(done, each));
            }
            await new Promise(done => setTimeout(done, each));
            if (this.gone || this.filling !== filling) return;
        }
        // The theme or the light changed meanwhile: all is drawn already.
        if (!filling.ended) this.sort(last, this.layers, over);
        this.tell('Filled', run);
    }

    clear() {
        this.filling = null;
        this.points = new Float32Array();
        this.paths = null;
        this.picked = -1;
        this.lens = null;
        this.dots.replaceChildren();
        this.over.replaceChildren();
    }

    style(layers, over) {
        this.cover(over);
        this.layers = layers;
        const old = this.paths;
        this.paths = layers.map((layer, kind) =>
            paint(layer, this.words[kind], this.points, layer.radius, layer.line, layer.opacity, old?.[kind]));
        if (!old) this.dots.replaceChildren(...this.paths, this.covers);
        this.drawLens();
    }

    /** The marks of the words practiced today, or a few named words, larger and over all the others. */
    cover(over) {
        this.covers ??= element('g', {});
        this.marked = new Set(over?.marked);
        this.lensMark = over?.lensMark ?? 0;
        this.raisedAt = new Map(over?.words.map(word => [word.word, word]));
        this.covers.replaceChildren(...(over?.layers ?? []).map(({ color, line, path }) => {
            const drawn = element('path', { d: path, ...inked(line) });
            drawn.style.color = color ? `var(--ss-source-${color})` : 'var(--bs-body-bg)';
            return drawn;
        }));
    }

    mark(picked) {
        // While a finger is down the word under it counts, not the answer to an earlier place.
        if (this.dragging || picked === this.picked) return;
        this.picked = picked;
        this.drawLens();
    }

    drawLens() {
        this.lens = lensFor(this.points, this.spacing, this.picked, this.width, this.height);
        if (this.picked < 0 || this.picked * 2 >= this.points.length) {
            this.over.replaceChildren();
            return;
        }
        const larger = this.raisedAt.get(this.picked);
        const [x, y] = larger ? [larger.x, larger.y] : [this.points[this.picked * 2], this.points[this.picked * 2 + 1]];
        const radius = larger?.radius ?? this.layers[this.kinds[this.picked]].radius;
        const drawn = [element('circle', { class: 'mountain-picked', cx: x, cy: y, r: Math.max(radius + 3, 6) })];
        if (this.lens) {
            const { lens } = this;
            const rim = { cx: lens.x, cy: lens.y, r: LENS_RADIUS - 1 };
            const cut = element('clipPath', { id: this.rim });
            cut.append(element('circle', rim));
            const inside = element('g', { 'clip-path': `url(#${this.rim})` });
            drawn.push(element('circle', { class: 'mountain-lens', ...rim }), cut, inside);
            this.layers.forEach((layer, kind) => {
                const own = [...lens.words.keys()].filter(at => this.kinds[lens.words[at]] === kind);
                if (own.length) inside.append(paint(layer, own, lens.points, layer.lensRadius, layer.lensLine, layer.lensOpacity));
                const marks = own.filter(at => this.marked.has(lens.words[at]));
                if (marks.length) inside.append(paint(layer, marks, lens.points, this.lensMark, 0, 1));
            });
            // The rim again, over what is cut off at it.
            drawn.push(element('circle', { class: 'mountain-lens-rim', ...rim }));
            const middle = lens.words.indexOf(lens.picked);
            drawn.push(element('circle', { class: 'mountain-picked', cx: lens.points[middle * 2], cy: lens.points[middle * 2 + 1], r: 16 }));
        }
        this.over.replaceChildren(...drawn);
    }

    /** A place on the page as one in the picture, which can be another size until the new one has come. */
    place(event) {
        const at = new DOMPoint(event.clientX, event.clientY).matrixTransform(this.dots.getScreenCTM().inverse());
        return [at.x, at.y];
    }

    down(event) {
        if (!event.isPrimary || event.button !== 0 || !this.paths) return;
        this.start = { x: event.clientX, y: event.clientY };
        this.stage.setPointerCapture(event.pointerId);
    }

    move(event) {
        if (!this.start || !event.isPrimary) return;
        if (!this.dragging) {
            const across = Math.abs(event.clientX - this.start.x);
            const along = Math.abs(event.clientY - this.start.y);
            // A finger that goes up or down scrolls the page; one that started sideways may go anywhere.
            if (Math.hypot(across, along) < MOVED || (event.pointerType === 'touch' && along > across)) return;
        }
        this.dragging = true;
        this.choose(pick(this.points, null, ...this.place(event)), false);
    }

    up(event) {
        if (!this.start || !event.isPrimary) return;
        const { dragging: dragged, start } = this;
        this.start = null;
        this.dragging = false;
        if (dragged) this.sendPicked();
        else if (Math.hypot(event.clientX - start.x, event.clientY - start.y) < MOVED * 2) this.choose(pick(this.points, this.lens, ...this.place(event)), true);
    }

    /** The browser took the finger to scroll the page. */
    cancel() {
        this.start = null;
        if (this.dragging) this.sendPicked();
        this.dragging = false;
    }

    /** A drag past the edge keeps the last word; a tap beside the mountain picks none. */
    choose(picked, tapped) {
        if (picked === this.picked || (picked < 0 && !tapped)) return;
        this.picked = picked;
        this.drawLens();
        this.sendPicked();
    }

    /** One at a time, and then the last one: a slow connection gets fewer, not a queue. */
    async sendPicked() {
        if (this.sending) return;
        this.sending = true;
        while (this.sent !== this.picked && !this.gone) {
            this.sent = this.picked;
            await this.tell('Picked', this.picked);
        }
        this.sending = false;
        this.sent = undefined;
    }

    key(event) {
        if (event.altKey || event.ctrlKey || event.metaKey) return;
        const name = KEYS[event.key] ?? (event.key === 'Escape' && this.picked >= 0 ? 'close' : null);
        if (!name) return;
        event.preventDefault();
        event.stopPropagation();
        this.tell('Key', name);
    }

    async tell(method, ...values) {
        if (this.gone) return;
        try {
            await this.dotnet.invokeMethodAsync(method, ...values);
        } catch (error) {
            // The page was left, or the connection is down, which the app says by itself.
            if (!this.gone) console.warn('The mountain could not reach the app.', error);
        }
    }

    focus() {
        this.stage.focus({ preventScroll: true });
    }

    dispose() {
        this.gone = true;
        clearTimeout(this.settles);
        this.sizes.disconnect();
        this.listeners?.abort();
        this.dots.remove();
        this.over.remove();
    }
}

export const create = (stage, dotnet, touchable) => new Picture(stage, dotnet, touchable);
