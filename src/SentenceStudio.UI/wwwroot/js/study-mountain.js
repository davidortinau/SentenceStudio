// Measures what Study leaves for today's mountain (StudyMountain.razor). The rule for the room is .NET's
// (StudyMountainRoom), and the mountain stands over the board, so nothing here moves a card.

class Board {
    constructor(element, dotnet) {
        this.dotnet = dotnet;
        this.board = element.closest('.study-board');
        this.page = element.closest('main');
        this.sizes = new ResizeObserver(() => {
            cancelAnimationFrame(this.frame);
            this.frame = requestAnimationFrame(() => this.measure());
        });
        for (const part of [this.page, this.board, ...this.board.querySelectorAll('.study-header, .study-header-left, .study-focus-column, .study-activities-column')])
            this.sizes.observe(part);
    }

    measure() {
        if (this.gone || !this.board.isConnected) return;
        const origin = this.board.getBoundingClientRect();
        const box = name => {
            const rect = this.board.querySelector(name).getBoundingClientRect();
            return { left: rect.left - origin.left, top: rect.top - origin.top, right: rect.right - origin.left, bottom: rect.bottom - origin.top, width: rect.width };
        };
        const column = box('.study-focus-column');
        const activities = box('.study-activities-column');
        const text = box('.study-header-left');
        const beside = activities.left > column.right;
        // The page without scrolling, and not past the end of the activities when they are shorter than it.
        const page = this.page.getBoundingClientRect();
        const bottom = page.top + this.page.clientHeight - 16 - (origin.top + this.page.scrollTop);
        const wanted = column.bottom + 16 + column.width * 0.866;
        // The language menu's own buttons are in the page too, and have no size while it is closed.
        const lines = [...this.board.querySelectorAll('.study-header-left button, .study-header-left h2, .study-summary > div:not(.text-secondary-ss) > span, .study-summary > .text-secondary-ss')]
            .filter(part => part.offsetParent !== null)
            .map(part => {
                const range = document.createRange();
                range.selectNodeContents(part);
                const rect = range.getBoundingClientRect();
                return { right: Math.ceil(rect.right - origin.left - text.left), top: Math.round(rect.top - origin.top - text.top), bottom: Math.round(rect.bottom - origin.top - text.top) };
            });
        const style = getComputedStyle(document.documentElement);
        const found = {
            beside, columnLeft: column.left, columnWidth: column.width, columnHeight: Math.min(bottom, Math.max(activities.bottom, wanted)), used: column.bottom,
            rowTop: text.top, rowRight: activities.right, rowWidth: activities.right - text.left, textHeight: text.bottom - text.top,
            lines, textScale: (parseFloat(style.getPropertyValue('--ss-font-scale')) || 1) * parseFloat(style.fontSize) / 16
        };
        for (const name of Object.keys(found)) if (typeof found[name] === 'number' && name !== 'textScale') found[name] = Math.round(found[name]);
        const told = JSON.stringify(found);
        if (told === this.told) return;
        this.told = told;
        this.dotnet.invokeMethodAsync('Measured', found).catch(error => {
            if (!this.gone) console.warn('Study could not say how much room there is.', error);
        });
    }

    dispose() {
        this.gone = true;
        cancelAnimationFrame(this.frame);
        this.sizes.disconnect();
    }
}

export const watch = (element, dotnet) => new Board(element, dotnet);
