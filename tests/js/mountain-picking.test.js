// The browser's picking rule against the shared one, on the same dots.
// Run: node --test tests/js/mountain-picking.test.js
import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { LENS_DOT_RADIUS, LENS_RADIUS, REACH, circlePath, lensFor, nearest, pick } from '../../src/SentenceStudio.UI/wwwroot/js/mountain-picking.js';

const fixture = JSON.parse(readFileSync(new URL('../fixtures/mountain/picking.json', import.meta.url)));
const close = (actual, expected, what) => assert.ok(Math.abs(actual - expected) < 0.02, `${what}: ${actual} for ${expected}`);

describe('the picking rule is the shared one', () => {
    it('has its distances', () => {
        assert.equal(REACH, fixture.reach);
        assert.equal(LENS_RADIUS, fixture.radius);
        close(LENS_DOT_RADIUS, fixture.dotRadius, 'dot');
    });

    for (const { words, width, height, spacing, points: dots, lenses, places, path } of fixture.cases) {
        const points = Float32Array.from(dots);
        describe(`${words} words in ${width} x ${height}`, () => {
            it('picks the same word for a drag and, through the lens, for a tap', () => {
                places.forEach((place, at) => {
                    assert.equal(pick(points, null, place.x, place.y), place.nearest, `drag at ${place.x}, ${place.y}`);
                    const lens = lensFor(points, spacing, (at + 1) * 37 % words, width, height);
                    assert.equal(pick(points, lens, place.x, place.y), place.inLens, `tap at ${place.x}, ${place.y}`);
                });
            });

            it('opens the same lens', () => {
                assert.equal(lensFor(points, spacing, 0, width, height) === null, lenses.length === 0);
                for (const expected of lenses) {
                    const lens = lensFor(points, spacing, expected.picked, width, height);
                    assert.deepEqual(lens.words, expected.words);
                    close(lens.x, expected.x, 'x');
                    close(lens.y, expected.y, 'y');
                    expected.points.forEach((value, at) => close(lens.points[at], value, `dot ${at}`));
                }
            });

            it('draws the same path', () => {
                const numbers = text => text.match(/-?[\d.]+/g).map(Number);
                const drawn = circlePath(points, [...Array(Math.min(12, words)).keys()], spacing * 0.42);
                assert.equal(drawn.replace(/[\d.]+/g, '#'), path.replace(/[\d.]+/g, '#'));
                numbers(drawn).forEach((value, at) => close(value, numbers(path)[at], `number ${at}`));
            });
        });
    }

    it('picks nothing without words or a picked one', () => {
        assert.equal(nearest(new Float32Array(), 1, 1), -1);
        assert.equal(lensFor(new Float32Array([5, 5]), 4, -1, 100, 100), null);
        assert.equal(lensFor(new Float32Array([5, 5]), 4, 1, 100, 100), null);
    });
});
