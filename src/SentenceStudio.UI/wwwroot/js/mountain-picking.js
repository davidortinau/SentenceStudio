// Which word a place on the mountain is, and the lens over it: the rule of MountainLayout.Nearest and
// MountainLens, here so that a drag does not wait for the connection. tests/js/mountain-picking.test.js
// compares both on the same dots (tests/fixtures/mountain/picking.json, written by MountainPickingFixtureTests).
// points: x and y of each word, one after another.

export const REACH = 24;
export const LENS_RADIUS = 66;
export const LENS_SPACING = 30;
export const LENS_DOT_RADIUS = LENS_SPACING * 0.42;
const NEEDED_UNDER = 16;
const GAP = 28;

/** The dot closest to a place, or -1 when none is within reach. */
export function nearest(points, x, y, reach = REACH) {
    let best = -1;
    let distance = reach * reach;
    for (let at = 0; at * 2 < points.length; at++) {
        const dx = points[at * 2] - x;
        const dy = points[at * 2 + 1] - y;
        const found = dx * dx + dy * dy;
        if (found <= distance) {
            best = at;
            distance = found;
        }
    }
    return best;
}

const inside = (at, room) => room < LENS_RADIUS * 2 ? room / 2 : Math.min(Math.max(at, LENS_RADIUS), room - LENS_RADIUS);

/** The lens for a picked word; null when none is picked or its neighbours can be touched as they are. */
export function lensFor(points, spacing, picked, width, height) {
    if (picked < 0 || picked * 2 >= points.length || spacing >= NEEDED_UNDER) return null;
    const wordX = points[picked * 2];
    const wordY = points[picked * 2 + 1];
    const above = wordY - GAP - LENS_RADIUS;
    const x = inside(wordX, width);
    const y = inside(above >= LENS_RADIUS ? above : wordY + GAP + LENS_RADIUS, height);
    const scale = LENS_SPACING / spacing;
    const far = (LENS_RADIUS + LENS_DOT_RADIUS) / scale;
    const lens = { x, y, picked, words: [], points: [] };
    for (let at = 0; at * 2 < points.length; at++) {
        const dx = points[at * 2] - wordX;
        const dy = points[at * 2 + 1] - wordY;
        if (dx * dx + dy * dy >= far * far) continue;
        lens.words.push(at);
        lens.points.push(x + dx * scale, y + dy * scale);
    }
    return lens;
}

/** The word a tap or a drag picks, or -1. Pass the open lens for a tap, and null for a drag. */
export function pick(points, lens, x, y) {
    if (!lens || (x - lens.x) * (x - lens.x) + (y - lens.y) * (y - lens.y) > LENS_RADIUS * LENS_RADIUS)
        return nearest(points, x, y);
    const at = nearest(lens.points, x, y);
    return at < 0 ? lens.picked : lens.words[at];
}

const short = value => String(Math.round(value * 100) / 100);

/** Circles of one radius as one SVG path, as MountainLayer.SvgPath writes them. */
export function circlePath(points, words, radius) {
    const r = short(radius);
    const d = short(radius * 2);
    let path = '';
    for (const at of words)
        path += `M${short(points[at * 2] - radius)} ${short(points[at * 2 + 1])}a${r} ${r} 0 1 0 ${d} 0a${r} ${r} 0 1 0-${d} 0z`;
    return path;
}
