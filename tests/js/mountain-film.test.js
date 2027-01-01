// The weeks the browser plays against the shared rule's own pictures (MountainOverTimeTests writes the fixture).
// Run: node --test tests/js/mountain-film.test.js
import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { Film } from '../../src/SentenceStudio.UI/wwwroot/js/mountain-film.js';

const fixture = JSON.parse(readFileSync(new URL('../fixtures/mountain/film.json', import.meta.url)));
const film = () => new Film({ ...fixture.film, color: Uint8Array.from(Buffer.from(fixture.film.color, 'base64')) });
const check = (played, week) => {
    assert.equal(played.to(week), week);
    assert.deepEqual([...played.isKnown.keys()].filter(at => played.isKnown[at]), fixture.weeks[week].known, `known in week ${week}`);
    assert.deepEqual(played.changed.sort((one, other) => one - other), fixture.weeks[week].ringed, `changed in week ${week}`);
};

describe('the mountain over time', () => {
    it('is the shared rule in every week, forwards, backwards and by jumps', () => {
        const played = film();
        const weeks = fixture.weeks.map((_, week) => week);
        for (const week of weeks) check(played, week);
        for (const week of weeks.toReversed()) check(played, week);
        for (const week of weeks) check(played, week * 17 % weeks.length);
    });

    it('stays inside the weeks', () => {
        const played = film();
        assert.equal(played.to(-3), 0);
        assert.equal(played.to(9999), fixture.weeks.length - 1);
    });

    it('is at the same week at the same time', () => {
        const played = film();
        for (const { seconds, week } of fixture.times) assert.equal(played.weekAt(seconds), week, `${seconds} s`);
    });

    it('goes to the same moments', () => {
        const played = film();
        fixture.next.forEach((next, week) => {
            played.to(week);
            assert.equal(played.toMoment(1), next, `after week ${week}`);
            assert.equal(played.toMoment(-1), fixture.previous[week], `before week ${week}`);
        });
    });
});
