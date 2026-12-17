/**
 * Reusable pagination component aligned with Backend PagedResult<T> properties.
 */

/**
 * Computes windowed page numbers and '...' ellipsis markers.
 * @param {number} pageNumber - 1-based current page.
 * @param {number} totalPages - Total available pages.
 * @returns {Array<number | '...'>}
 */
export function calculatePageWindow(pageNumber, totalPages) {
    const total = Math.max(0, Number.parseInt(totalPages, 10) || 0);
    if (total <= 0) return [];
    if (total === 1) return [1];

    const current = Math.min(Math.max(1, Number.parseInt(pageNumber, 10) || 1), total);
    if (total <= 5) {
        return Array.from({ length: total }, (_, idx) => idx + 1);
    }

    const pages = new Set([1, total, current]);
    if (current - 1 >= 1) pages.add(current - 1);
    if (current + 1 <= total) pages.add(current + 1);

    if (current <= 3) {
        pages.add(2);
        pages.add(3);
    }
    if (current >= total - 2) {
        pages.add(total - 1);
        pages.add(total - 2);
    }

    const sorted = Array.from(pages).sort((a, b) => a - b);
    const result = [];

    for (let i = 0; i < sorted.length; i++) {
        const page = sorted[i];
        if (i > 0) {
            const prev = sorted[i - 1];
            if (page - prev === 2) {
                result.push(prev + 1);
            } else if (page - prev > 2) {
                result.push('...');
            }
        }
        result.push(page);
    }

    return result;
}

/**
 * Renders pagination controls and summary into container based on PagedResult<T>.
 * @param {HTMLElement | null | undefined} container
 * @param {{
 *   pageNumber: number,
 *   pageSize: number,
 *   totalCount: number,
 *   totalPages: number,
 *   hasPreviousPage: boolean,
 *   hasNextPage: boolean
 * } | null | undefined} pagedResult
 * @param {(targetPage: number) => void} onPageChange
 */
export function renderPagination(container, pagedResult, onPageChange) {
    if (!container) return;

    container.replaceChildren();

    if (!pagedResult || (pagedResult.totalPages ?? 0) <= 1 || (pagedResult.totalCount ?? 0) <= 0) {
        container.classList?.add('hidden');
        return;
    }

    container.classList?.remove('hidden');

    const {
        pageNumber,
        pageSize,
        totalCount,
        totalPages,
        hasPreviousPage,
        hasNextPage
    } = pagedResult;

    const wrapper = document.createElement('div');
    wrapper.className = 'pagination';

    const start = (pageNumber - 1) * pageSize + 1;
    const end = Math.min(pageNumber * pageSize, totalCount);

    const summary = document.createElement('span');
    summary.className = 'pagination-summary';
    summary.textContent = `Showing ${start}\u2013${end} of ${totalCount} items`;
    wrapper.appendChild(summary);

    const controls = document.createElement('div');
    controls.className = 'pagination-controls';
    controls.setAttribute('role', 'navigation');
    controls.setAttribute('aria-label', 'Pagination');

    const prevBtn = document.createElement('button');
    prevBtn.type = 'button';
    prevBtn.className = 'page-btn';
    prevBtn.textContent = 'Previous';
    prevBtn.disabled = !hasPreviousPage;
    if (hasPreviousPage) {
        prevBtn.addEventListener('click', () => onPageChange?.(pageNumber - 1));
    }
    controls.appendChild(prevBtn);

    const items = calculatePageWindow(pageNumber, totalPages);
    for (const item of items) {
        if (item === '...') {
            const ellipsis = document.createElement('span');
            ellipsis.className = 'page-ellipsis text-muted';
            ellipsis.setAttribute('aria-hidden', 'true');
            ellipsis.textContent = '...';
            controls.appendChild(ellipsis);
        } else {
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'page-btn';
            btn.textContent = String(item);

            if (item === pageNumber) {
                btn.classList.add('active');
                btn.setAttribute('aria-current', 'page');
                btn.disabled = true;
            } else {
                btn.addEventListener('click', () => onPageChange?.(item));
            }
            controls.appendChild(btn);
        }
    }

    const nextBtn = document.createElement('button');
    nextBtn.type = 'button';
    nextBtn.className = 'page-btn';
    nextBtn.textContent = 'Next';
    nextBtn.disabled = !hasNextPage;
    if (hasNextPage) {
        nextBtn.addEventListener('click', () => onPageChange?.(pageNumber + 1));
    }
    controls.appendChild(nextBtn);

    wrapper.appendChild(controls);
    container.appendChild(wrapper);
}
