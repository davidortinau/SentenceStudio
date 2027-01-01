// The weeks of the mountain over time, as MountainFilm wrote them: each is its difference from the one before.
// tests/js/mountain-film.test.js compares them with the shared rule's own pictures.

export class Film {
    constructor(data) {
        Object.assign(this, data);
        this.week = -1;
        this.isKnown = new Uint8Array(data.color.length);
        this.last = data.met.length - 1;
    }

    /** Goes to a week, whichever way. */
    to(week) {
        const wanted = Math.max(0, Math.min(this.last, week));
        // A word turned in a week is turned back by going before it.
        while (this.week < wanted) for (const at of this.turned[++this.week]) this.isKnown[at] ^= 1;
        while (this.week > wanted) for (const at of this.turned[this.week--]) this.isKnown[at] ^= 1;
        return this.week;
    }

    /** The first of the words met this week; the last one is the one before met[week]. */
    get from() {
        return this.week > 0 ? this.met[this.week - 1] : 0;
    }

    /** The words with a ring this week. */
    get changed() {
        const without = new Set(this.unringed[this.week]);
        const words = [];
        for (let at = this.from; at < this.met[this.week]; at++) if (!without.has(at)) words.push(at);
        return words.concat(this.ringed[this.week]);
    }

    /** The week at a time of the playback, in seconds at the usual speed. */
    weekAt(seconds) {
        let week = 0;
        while (week < this.last && this.arrives[week + 1] <= seconds + 1e-6) week++;
        return week;
    }

    /** The week of the next (1) or previous (-1) moment; the last or the first week when there is none. */
    toMoment(by) {
        const weeks = by > 0 ? this.moments.filter(week => week > this.week) : this.moments.filter(week => week < this.week);
        return by > 0 ? weeks[0] ?? this.last : weeks.at(-1) ?? 0;
    }
}
