// GridStack owns placement and pointer handles. Blazor owns each chart's DOM.
// GridStack 12.3.3 is deployed locally with Web.
import './lib/gridstack/gridstack-all.js';

const grids = new WeakMap();

/** Синхронизирует сетку с плитками, которые отрисовал Blazor. */
export function sync(element, options) {
    let grid = grids.get(element);
    if (!grid) {
        grid = globalThis.GridStack.init({
            auto: false,
            column: options.columns,
            maxRow: options.rows,
            cellHeight: options.cellHeight,
            margin: 5,
            float: true,
            staticGrid: !options.editing,
            alwaysShowResizeHandle: true,
            handle: '.dashboard-drag-handle',
            resizable: { handles: 'se' }
        }, element);
        grids.set(element, grid);
    }

    grid.batchUpdate();
    for (const item of grid.engine.nodes.slice()) {
        if (item.el.parentElement !== element) {
            grid.removeWidget(item.el, false, false);
        }
    }

    for (const elementItem of element.children) {
        if (elementItem.classList.contains('grid-stack-item') && !elementItem.gridstackNode) {
            grid.makeWidget(elementItem);
        }
    }
    grid.batchUpdate(false);
}

/** Возвращает координаты и размеры плиток для сохранения страницы. */
export function readLayout(element) {
    const grid = grids.get(element);
    if (!grid) {
        return [];
    }

    // Экспорт GridStack может опустить размеры, совпадающие с минимумом плитки.
    return grid.getGridItems()
        .map(item => item.gridstackNode)
        .filter(node => node)
        .map(({ id, x, y, w, h }) => ({ id, x, y, width: w, height: h }));
}

/** Освобождает экземпляр GridStack и его обработчики. */
export function dispose(element) {
    grids.get(element)?.destroy(false);
    grids.delete(element);
}
