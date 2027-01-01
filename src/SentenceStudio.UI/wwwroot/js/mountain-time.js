// Plays the mountain over time (MountainOverTime.razor) from data sent once. A canvas and not SVG: it draws the
// whole mountain several times a second.
import { Film } from './mountain-film.js';

const SVG = 'http://www.w3.org/2000/svg';
const GRAPH = 66;
const EDGE = 11;
const KEYS = { ArrowRight: 1, ArrowUp: 1, ArrowLeft: -1, ArrowDown: -1 };
const full = Math.PI * 2;

const svg = (name, attributes, parent) => {
    const made = document.createElementNS(SVG, name);
    for (const [key, value] of Object.entries(attributes)) made.setAttribute(key, value);
    parent?.append(made);
    return made;
};

class Player {
    constructor(root, dotnet, culture) {
        this.root = root;
        this.dotnet = dotnet;
        this.number = new Intl.NumberFormat(culture);
        this.culture = culture;
        this.parts = Object.fromEntries([...root.querySelectorAll('[data-part]')].map(part => [part.dataset.part, part]));
        this.canvas = this.parts.stage.querySelector('canvas');
        this.pen = this.canvas.getContext('2d');
        this.still = document.createElement('canvas');
        this.speed = 1;
        this.time = 0;
        this.size = { width: 0, height: 0 };
        this.calm = matchMedia('(prefers-reduced-motion: reduce)');
        this.sizes = new ResizeObserver(() => this.resized());
        this.sizes.observe(this.parts.stage);
        this.sizes.observe(this.parts.graph);
        this.looks = new MutationObserver(() => this.redraw());
        this.looks.observe(document.documentElement, { attributeFilter: ['data-bs-theme', 'data-ss-theme'] });
        this.listeners = new AbortController();
        const on = (target, name, handle) => target.addEventListener(name, handle.bind(this), { signal: this.listeners.signal });
        on(this.parts.play, 'click', () => this.playing ? this.pause() : this.play());
        on(this.parts.previous, 'click', () => this.choose(this.film.toMoment(-1)));
        on(this.parts.next, 'click', () => this.choose(this.film.toMoment(1)));
        on(this.parts.speed, 'click', this.changeSpeed);
        on(this.parts.slider, 'keydown', this.key);
        on(this.parts.slider, 'pointerdown', this.down);
        on(this.parts.slider, 'pointermove', this.move);
        for (const name of ['pointerup', 'pointercancel']) on(this.parts.slider, name, () => { this.held = false; });
        on(document, 'visibilitychange', () => document.hidden && this.pause());
    }

    resized() {
        const { clientWidth: width, clientHeight: height } = this.parts.stage;
        // Another view stands in its place.
        if (width < 1 || height < 1) {
            this.pause();
            return;
        }
        if (this.film) this.drawGraph();
        if (width === this.size.width && height === this.size.height) return;
        const first = this.size.width === 0;
        this.size = { width, height };
        clearTimeout(this.settles);
        this.settles = setTimeout(() => this.dotnet.invokeMethodAsync('Resized', width, height).catch(error => {
            if (!this.gone) console.warn('The mountain over time could not reach the app.', error);
        }), first ? 0 : 180);
    }

    load(data) {
        this.film = new Film(data);
        this.time = this.film.lasts;
        this.parts.slider.setAttribute('aria-valuemax', this.film.last + 1);
        this.film.to(this.film.last);
    }

    places(bytes, spacing, width, height, dark, light) {
        this.points = new Float32Array(bytes.slice().buffer);
        this.look = { dark, light };
        this.room = { width, height };
        this.scale = Math.max(1, devicePixelRatio || 1);
        for (const canvas of [this.canvas, this.still]) {
            canvas.width = Math.round(width * this.scale);
            canvas.height = Math.round(height * this.scale);
        }
        this.drawGraph();
        this.show(this.film.week, false);
    }

    // ---- The picture

    circle(pen, at, radius) {
        const [x, y] = [this.points[at * 2], this.points[at * 2 + 1]];
        pen.moveTo(x + radius, y);
        pen.arc(x, y, radius, 0, full);
    }

    /** Words in their colours; grown says how large, 1 is whole. */
    words(pen, words, look, css, grown = 1) {
        const { film } = this;
        const groups = new Map();
        for (const at of words) {
            const kind = film.color[at] * 2 + film.isKnown[at];
            if (!groups.has(kind)) groups.set(kind, []);
            groups.get(kind).push(at);
        }
        for (const [kind, own] of groups) {
            const dot = (kind % 2 ? look.known : look.met)[kind >> 1];
            const color = css.getPropertyValue(`--ss-source-${film.colors[kind >> 1]}`);
            pen.globalAlpha = dot.opacity;
            pen.beginPath();
            for (const at of own) this.circle(pen, at, dot.radius * grown);
            if (dot.line > 0) {
                pen.lineWidth = dot.line * grown;
                pen.strokeStyle = color;
                pen.stroke();
            } else {
                pen.fillStyle = color;
                pen.fill();
            }
        }
        pen.globalAlpha = 1;
    }

    clear(pen) {
        pen.setTransform(1, 0, 0, 1, 0, 0);
        pen.clearRect(0, 0, this.canvas.width, this.canvas.height);
        pen.setTransform(this.scale, 0, 0, this.scale, 0, 0);
    }

    /** What does not move in a week is drawn once: the places to come and the words that did not change. */
    prepare() {
        const { film } = this;
        const css = getComputedStyle(this.parts.stage);
        const look = this.look[document.documentElement.dataset.bsTheme === 'light' ? 'light' : 'dark'];
        const changed = film.changed;
        const moving = new Set(changed);
        const pen = this.still.getContext('2d');
        this.clear(pen);
        pen.fillStyle = css.getPropertyValue('--bs-border-color');
        pen.beginPath();
        for (let at = film.met[film.week]; at < film.color.length; at++) this.circle(pen, at, look.toCome);
        pen.fill();
        const settled = [];
        for (let at = 0; at < film.met[film.week]; at++) if (!moving.has(at)) settled.push(at);
        this.words(pen, settled, look, css);
        this.drawn = { css, look, changed, met: changed.filter(at => at >= film.from), turned: changed.filter(at => at < film.from) };
    }

    redraw() {
        if (!this.points) return;
        this.prepare();
        this.draw(1);
    }

    /** The week as far as its changes have come, 1 is whole. */
    draw(moved) {
        const { css, look, met, turned, changed } = this.drawn;
        const { pen } = this;
        this.clear(pen);
        pen.setTransform(1, 0, 0, 1, 0, 0);
        pen.drawImage(this.still, 0, 0);
        pen.setTransform(this.scale, 0, 0, this.scale, 0, 0);
        this.words(pen, turned, look, css);
        this.words(pen, met, look, css, moved);
        // Light in dark mode and dark in light mode: the text's colour.
        pen.globalAlpha = moved;
        pen.strokeStyle = css.getPropertyValue('--bs-body-color');
        pen.lineWidth = look.ringLine;
        pen.beginPath();
        for (const at of changed) this.circle(pen, at, look.ring);
        pen.stroke();
        pen.globalAlpha = 1;
    }

    // ---- A week

    show(week, moves) {
        const { film, parts } = this;
        film.to(week);
        week = film.week;
        parts.met.textContent = this.number.format(film.met[week]);
        parts['met-name'].textContent = film.met[week] === 1 ? parts['met-name'].dataset.one : parts['met-name'].dataset.many;
        parts.known.textContent = parts.known.dataset.text.replace('{0}', this.number.format(film.known[week]));
        // On a phone the mountain comes close to the date.
        const isNarrow = parts.stage.clientWidth < 27 * parseFloat(getComputedStyle(this.root).fontSize);
        parts.month.textContent = (isNarrow ? film.shortMonth : film.month)[week];
        parts.title.textContent = film.title[week];
        parts.detail.textContent = film.detail[week];
        parts.slider.setAttribute('aria-valuenow', week + 1);
        parts.slider.setAttribute('aria-valuetext', film.spoken[week]);
        this.markGraph();
        cancelAnimationFrame(this.moving);
        this.prepare();
        if (!moves || this.calm.matches) {
            this.draw(1);
            return;
        }
        const began = performance.now();
        const takes = Math.min(260, (film.arrives[1] ?? 1) * 800 / this.speed);
        const step = now => {
            const moved = Math.min(1, Math.max(0, now - began) / takes);
            this.draw(moved);
            if (moved < 1 && !this.gone) this.moving = requestAnimationFrame(step);
        };
        this.moving = requestAnimationFrame(step);
    }

    /** A week the learner chose: it stands still there, and plays on from it. */
    choose(week) {
        this.pause();
        this.show(week, false);
        this.time = this.film.arrives[this.film.week];
    }

    play() {
        if (!this.film || !this.points || this.playing) return;
        if (this.film.week === this.film.last) {
            this.time = 0;
            this.show(0, false);
        }
        this.playing = true;
        this.buttons();
        let before = performance.now();
        const step = now => {
            if (!this.playing) return;
            // A page that could not draw for a while goes on from where it was.
            this.time += Math.min(250, Math.max(0, now - before)) / 1000 * this.speed;
            before = now;
            const week = this.film.weekAt(this.time);
            if (week !== this.film.week) {
                this.show(week, week === this.film.week + 1);
                if (this.film.moments.includes(week)) this.parts.said.textContent = `${this.film.month[week]}. ${this.film.title[week]}. ${this.film.detail[week]}`;
            }
            if (this.time >= this.film.lasts) this.pause();
            else this.next = requestAnimationFrame(step);
        };
        this.next = requestAnimationFrame(step);
    }

    pause() {
        if (!this.playing) return;
        this.playing = false;
        cancelAnimationFrame(this.next);
        this.buttons();
    }

    buttons() {
        const { play } = this.parts;
        const name = this.playing ? play.dataset.pause : play.dataset.play;
        play.setAttribute('aria-label', name);
        play.title = name;
        play.firstElementChild.className = `bi ${this.playing ? 'bi-pause-fill' : 'bi-play-fill'}`;
    }

    changeSpeed() {
        this.speed = this.speed === 1 ? 2 : 1;
        this.parts.speed.textContent = `${this.speed}×`;
        this.parts.speed.setAttribute('aria-label', this.parts.speed.dataset.text.replace('{0}', this.speed));
    }

    // ---- The graph, which is the slider

    x(week) {
        return EDGE + (this.film.last === 0 ? 0 : week / this.film.last * (this.wide - EDGE * 2));
    }

    y(words) {
        return GRAPH - 2 - words / Math.max(1, this.film.met[this.film.last]) * (GRAPH - 2 - EDGE);
    }

    drawGraph() {
        const { film, parts } = this;
        const wide = parts.graph.clientWidth;
        if (wide < 1 || wide === this.wide) return;
        this.wide = wide;
        const line = counts => counts.map((count, week) => `${week ? 'L' : 'M'}${this.x(week).toFixed(1)} ${this.y(count).toFixed(1)}`).join('');
        const area = counts => `${line(counts)}L${this.x(film.last).toFixed(1)} ${GRAPH - 2}L${this.x(0).toFixed(1)} ${GRAPH - 2}Z`;
        const graph = svg('svg', { width: wide, height: GRAPH, viewBox: `0 0 ${wide} ${GRAPH}` });
        svg('path', { class: 'mountain-graph-all', d: area(film.met) }, graph);
        const clip = svg('clipPath', { id: 'mountain-graph-played' }, graph);
        this.played = svg('rect', { x: 0, y: 0, height: GRAPH }, clip);
        const played = svg('g', { 'clip-path': 'url(#mountain-graph-played)' }, graph);
        svg('path', { class: 'mountain-graph-met', d: area(film.met) }, played);
        svg('path', { class: 'mountain-graph-known', d: area(film.known) }, played);
        svg('path', { class: 'mountain-graph-met-line', d: line(film.met) }, played);
        this.dots = film.moments.map(week => svg('circle', { class: 'mountain-graph-moment', cx: this.x(week), cy: this.y(film.met[week]), r: 4 }, graph));
        this.now = svg('line', { class: 'mountain-graph-now', y1: 2, y2: GRAPH }, graph);
        this.handle = svg('circle', { class: 'mountain-graph-handle', r: 8 }, graph);
        parts.graph.replaceChildren(graph);

        // As many dates as have room, evenly, and today at the end.
        const long = film.last > 56;
        const format = new Intl.DateTimeFormat(this.culture, { month: 'short', ...(long ? { year: 'numeric' } : {}), timeZone: 'UTC' });
        const size = parseFloat(getComputedStyle(parts.dates).fontSize);
        const many = Math.max(1, Math.min(film.last, Math.floor(wide / (size * (long ? 6.5 : 4)))));
        parts.dates.replaceChildren(...Array.from({ length: many }, (_, at) => {
            const date = document.createElement('span');
            const isLast = at === many - 1;
            const week = Math.round(at * film.last / Math.max(1, many - 1));
            date.textContent = isLast ? parts.dates.dataset.today : format.format(new Date(`${film.starts[week]}T00:00Z`));
            // Under its own week; the ends keep inside.
            date.style.left = `${at === 0 ? 0 : isLast ? wide : this.x(week)}px`;
            date.style.transform = `translateX(${at === 0 ? 0 : isLast ? -100 : -50}%)`;
            return date;
        }));
        this.markGraph();
    }

    markGraph() {
        if (!this.handle) return;
        const { film } = this;
        const x = this.x(film.week);
        this.played.setAttribute('width', x);
        this.now.setAttribute('x1', x);
        this.now.setAttribute('x2', x);
        this.handle.setAttribute('cx', x);
        this.handle.setAttribute('cy', this.y(film.met[film.week]));
        this.dots.forEach((dot, at) => dot.classList.toggle('mountain-graph-past', film.moments[at] <= film.week));
    }

    weekOf(event) {
        const x = event.clientX - this.parts.graph.getBoundingClientRect().left - EDGE;
        return Math.round(Math.max(0, Math.min(1, x / (this.wide - EDGE * 2))) * this.film.last);
    }

    down(event) {
        if (!event.isPrimary || event.button !== 0 || !this.film) return;
        this.held = true;
        this.parts.slider.setPointerCapture(event.pointerId);
        this.choose(this.weekOf(event));
    }

    move(event) {
        if (!this.held || !event.isPrimary) return;
        const week = this.weekOf(event);
        if (week !== this.film.week) this.choose(week);
    }

    key(event) {
        if (event.altKey || event.ctrlKey || event.metaKey || !this.film) return;
        const { film } = this;
        if (event.key === ' ') this.playing ? this.pause() : this.play();
        else if (KEYS[event.key]) this.choose(film.week + KEYS[event.key]);
        else if (event.key === 'Home') this.choose(0);
        else if (event.key === 'End') this.choose(film.last);
        else return;
        event.preventDefault();
    }

    dispose() {
        this.gone = true;
        this.pause();
        clearTimeout(this.settles);
        cancelAnimationFrame(this.moving);
        this.sizes.disconnect();
        this.looks.disconnect();
        this.listeners.abort();
    }
}

export const create = (root, dotnet, culture) => new Player(root, dotnet, culture);
