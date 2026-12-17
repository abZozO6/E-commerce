/**
 * Admin Users Directory & Management page controller: search/filter/paginate users,
 * inspect details, toggle active status, and update roles with self/last-admin guards.
 */

import { initAdminPage } from '../../components/admin-layout.js';
import { renderPagination } from '../../components/pagination.js';
import { formatApiErrorMessage, showApiError, showToast } from '../../components/toast.js';
import { getById as getUserById, getUsers, updateRole, updateStatus } from '../../services/users.service.js';
import { debounce, formatDate, formatDateTime, getStatusBadgeClass, setButtonLoading } from '../../utils.js';
import { parseOrdersPageParam } from '../orders.js';

const USERS_PAGE_SIZE = 15;
const SELF_GUARD_TOOLTIP = 'You cannot modify your own role or active status';

/**
 * Returns true when targetUser represents the currently logged-in administrator.
 * @param {{ userId?: number | string } | null | undefined} targetUser
 * @param {{ userId?: number | string } | null | undefined} currentUser
 * @returns {boolean}
 */
export function isSelfUser(targetUser, currentUser) {
    const targetId = Number(targetUser?.userId);
    const currentId = Number(currentUser?.userId);
    return Number.isInteger(targetId) && targetId > 0 && targetId === currentId;
}

/**
 * Determines whether a user account is currently locked out.
 * Supports both timestamp-based `lockoutEnd` and boolean `isLockedOut` DTO fields.
 * @param {{ lockoutEnd?: string | null, isLockedOut?: boolean } | null | undefined} user
 * @param {Date} [now]
 * @returns {boolean}
 */
export function isAccountLocked(user, now = new Date()) {
    if (!user || typeof user !== 'object') return false;

    if (user.lockoutEnd !== null && user.lockoutEnd !== undefined && String(user.lockoutEnd).trim() !== '') {
        const lockoutMs = Date.parse(user.lockoutEnd);
        if (Number.isNaN(lockoutMs)) return false;
        return lockoutMs > now.getTime();
    }

    return user.isLockedOut === true;
}

function normalizeRoleFilter(rawRole) {
    if (typeof rawRole !== 'string') return '';
    const lower = rawRole.trim().toLowerCase();
    if (lower === 'customer') return 'Customer';
    if (lower === 'admin') return 'Admin';
    return '';
}

function normalizeIsActiveFilter(rawVal) {
    if (rawVal === true || rawVal === false) return rawVal;
    if (typeof rawVal !== 'string') return null;
    const lower = rawVal.trim().toLowerCase();
    if (lower === 'true') return true;
    if (lower === 'false') return false;
    return null;
}

/**
 * Parses ?searchTerm=&role=&isActive=&page= query params safely.
 * @param {string} [searchString]
 * @returns {{ searchTerm: string, role: string, isActive: boolean | null, pageNumber: number }}
 */
export function parseAdminUsersQuery(searchString = '') {
    const params = new URLSearchParams(searchString);
    const searchTerm = (params.get('searchTerm') ?? '').trim();
    const role = normalizeRoleFilter(params.get('role'));
    const isActive = normalizeIsActiveFilter(params.get('isActive'));
    const pageNumber = parseOrdersPageParam(searchString);

    return { searchTerm, role, isActive, pageNumber };
}

/**
 * Serializes user filter state to a clean query string (without leading '?').
 * @param {{ searchTerm?: string, role?: string, isActive?: boolean | null, pageNumber?: number }} state
 * @returns {string}
 */
export function serializeAdminUsersQuery(state = {}) {
    const params = new URLSearchParams();
    const searchTerm = typeof state.searchTerm === 'string' ? state.searchTerm.trim() : '';
    const role = normalizeRoleFilter(state.role);
    const isActive = normalizeIsActiveFilter(state.isActive);
    const pageNumber = Number(state.pageNumber) || 1;

    if (searchTerm) params.set('searchTerm', searchTerm);
    if (role) params.set('role', role);
    if (isActive !== null) params.set('isActive', String(isActive));
    if (pageNumber > 1) params.set('page', String(pageNumber));

    return params.toString();
}

/**
 * Applies a filter patch and resets pageNumber to 1 when any filter changes.
 * @param {{ searchTerm: string, role: string, isActive: boolean | null, pageNumber: number }} currentQuery
 * @param {Partial<{ searchTerm: string, role: string, isActive: boolean | null, pageNumber: number }>} patch
 */
export function applyAdminUsersFilterUpdate(currentQuery, patch = {}) {
    const nextSearch = patch.searchTerm !== undefined ? String(patch.searchTerm).trim() : currentQuery.searchTerm;
    const nextRole = patch.role !== undefined ? normalizeRoleFilter(patch.role) : currentQuery.role;
    const nextIsActive = patch.isActive !== undefined ? normalizeIsActiveFilter(patch.isActive) : currentQuery.isActive;

    const filterChanged =
        nextSearch !== currentQuery.searchTerm ||
        nextRole !== currentQuery.role ||
        nextIsActive !== currentQuery.isActive;

    const nextPage = filterChanged
        ? 1
        : Math.max(1, Number.parseInt(String(patch.pageNumber ?? currentQuery.pageNumber), 10) || 1);

    return {
        searchTerm: nextSearch,
        role: nextRole,
        isActive: nextIsActive,
        pageNumber: nextPage
    };
}

function createDetailRow(label, valueText) {
    const row = document.createElement('div');
    row.className = 'flex-between';
    row.style.gap = 'var(--space-2)';

    const labelEl = document.createElement('span');
    labelEl.className = 'text-secondary';
    labelEl.textContent = label;

    const valEl = document.createElement('span');
    valEl.textContent = valueText;

    row.append(labelEl, valEl);
    return row;
}

export async function initAdminUsersPage() {
    const currentUser = await initAdminPage('users');
    if (!currentUser) return;

    const searchInput = document.getElementById('users-search');
    const roleFilter = document.getElementById('users-role-filter');
    const statusFilter = document.getElementById('users-status-filter');
    const resetBtn = document.getElementById('users-reset-btn');
    const totalBadge = document.getElementById('users-total-badge');
    const pageErrorEl = document.getElementById('users-page-error');
    const tableWrap = document.getElementById('users-table-wrap');
    const paginationEl = document.getElementById('users-pagination');

    // Details modal DOM
    const detailsBackdrop = document.getElementById('user-details-backdrop');
    const udClose = document.getElementById('ud-close');
    const udDone = document.getElementById('ud-done');
    const udAlert = document.getElementById('ud-alert');
    const udLoading = document.getElementById('ud-loading');
    const udContent = document.getElementById('ud-content');
    const udRoleBadge = document.getElementById('ud-role-badge');
    const udStatusBadge = document.getElementById('ud-status-badge');
    const udLockoutBadge = document.getElementById('ud-lockout-badge');
    const udSelfBadge = document.getElementById('ud-self-badge');
    const udRows = document.getElementById('ud-rows');

    // Confirm modal DOM
    const confirmBackdrop = document.getElementById('user-confirm-backdrop');
    const ucTitle = document.getElementById('uc-title');
    const ucClose = document.getElementById('uc-close');
    const ucAlert = document.getElementById('uc-alert');
    const ucMessage = document.getElementById('uc-message');
    const ucWarning = document.getElementById('uc-warning');
    const ucCancel = document.getElementById('uc-cancel');
    const ucSubmit = document.getElementById('uc-submit');

    let queryState = parseAdminUsersQuery(window.location.search);
    let activeAbortController = null;
    let pendingAction = null;

    const syncControlsFromState = () => {
        searchInput.value = queryState.searchTerm;
        roleFilter.value = queryState.role;
        statusFilter.value = queryState.isActive === null ? '' : String(queryState.isActive);
    };

    const syncUrl = () => {
        const qs = serializeAdminUsersQuery(queryState);
        const url = qs ? `${window.location.pathname}?${qs}` : window.location.pathname;
        window.history.replaceState(null, '', url);
    };

    const setPageError = (message) => {
        if (!pageErrorEl) return;
        if (!message) {
            pageErrorEl.className = 'hidden';
            pageErrorEl.textContent = '';
            return;
        }
        pageErrorEl.className = 'alert alert-error';
        pageErrorEl.textContent = message;
    };

    const closeDetailsModal = () => {
        detailsBackdrop.classList.add('hidden');
        udAlert.classList.add('hidden');
        udAlert.textContent = '';
    };

    const closeConfirmModal = () => {
        confirmBackdrop.classList.add('hidden');
        pendingAction = null;
        ucAlert.classList.add('hidden');
        ucAlert.textContent = '';
    };

    const openDetailsModal = async (userId) => {
        udAlert.classList.add('hidden');
        udAlert.textContent = '';
        udLoading.classList.remove('hidden');
        udContent.classList.add('hidden');
        detailsBackdrop.classList.remove('hidden');

        try {
            const user = await getUserById(userId);
            const self = isSelfUser(user, currentUser);
            const locked = isAccountLocked(user);

            udRoleBadge.className = user.role === 'Admin' ? 'badge badge-neutral' : 'badge badge-info';
            udRoleBadge.textContent = user.role || 'Customer';

            udStatusBadge.className = `badge ${getStatusBadgeClass(user.isActive ? 'Active' : 'Inactive')}`;
            udStatusBadge.textContent = user.isActive ? 'Active' : 'Inactive';

            udLockoutBadge.classList.toggle('hidden', !locked);
            if (locked) {
                udLockoutBadge.className = 'badge badge-warning';
                udLockoutBadge.textContent = 'Locked';
            }

            udSelfBadge.classList.toggle('hidden', !self);

            const rows = [
                createDetailRow('User ID', `#${user.userId}`),
                createDetailRow('Full Name', user.fullName || '-'),
                createDetailRow('Email', user.email || '-'),
                createDetailRow('Role', user.role || '-'),
                createDetailRow('Account Status', user.isActive ? 'Active' : 'Inactive'),
                createDetailRow(
                    'Lockout Status',
                    locked
                        ? (user.lockoutEnd ? `Locked until ${formatDateTime(user.lockoutEnd)}` : 'Locked out')
                        : 'Not locked'
                ),
                createDetailRow('Member Since', formatDateTime(user.createdAt))
            ];

            udRows.replaceChildren(...rows);
            udLoading.classList.add('hidden');
            udContent.classList.remove('hidden');
        } catch (err) {
            udLoading.classList.add('hidden');
            udAlert.classList.remove('hidden');
            udAlert.textContent = formatApiErrorMessage(err, 'Unable to load user details.');
        }
    };

    const openConfirmAction = (actionConfig) => {
        pendingAction = actionConfig;
        ucTitle.textContent = actionConfig.title;
        ucMessage.textContent = actionConfig.message;
        ucWarning.textContent = actionConfig.warning;
        ucSubmit.textContent = actionConfig.submitLabel;
        ucSubmit.className = actionConfig.danger ? 'btn btn-danger' : 'btn btn-primary';
        ucAlert.classList.add('hidden');
        ucAlert.textContent = '';
        confirmBackdrop.classList.remove('hidden');
    };

    const renderUsersTable = (items) => {
        tableWrap.replaceChildren();
        if (!Array.isArray(items) || items.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'empty-state';
            empty.style.border = '0';
            const title = document.createElement('h3');
            title.className = 'empty-state-title';
            title.textContent = 'No users match the current filters';
            empty.appendChild(title);
            tableWrap.appendChild(empty);
            return;
        }

        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const hr = document.createElement('tr');
        for (const h of ['ID', 'Full Name', 'Email', 'Role', 'Account Status', 'Created', 'Actions']) {
            const th = document.createElement('th');
            th.textContent = h;
            hr.appendChild(th);
        }
        thead.appendChild(hr);

        const tbody = document.createElement('tbody');
        for (const user of items) {
            const tr = document.createElement('tr');
            const self = isSelfUser(user, currentUser);
            const locked = isAccountLocked(user);

            const idTd = document.createElement('td');
            idTd.textContent = `#${user.userId}`;

            const nameTd = document.createElement('td');
            const nameWrap = document.createElement('div');
            nameWrap.className = 'flex';
            nameWrap.style.gap = 'var(--space-2)';
            nameWrap.style.flexWrap = 'wrap';

            const nameSpan = document.createElement('strong');
            nameSpan.textContent = user.fullName || '-';
            nameWrap.appendChild(nameSpan);

            if (self) {
                const youBadge = document.createElement('span');
                youBadge.className = 'badge badge-info';
                youBadge.textContent = 'You';
                nameWrap.appendChild(youBadge);
            }
            nameTd.appendChild(nameWrap);

            const emailTd = document.createElement('td');
            emailTd.className = 'text-sm text-secondary';
            emailTd.textContent = user.email || '-';

            const roleTd = document.createElement('td');
            const roleBadge = document.createElement('span');
            roleBadge.className = user.role === 'Admin' ? 'badge badge-neutral' : 'badge badge-info';
            roleBadge.textContent = user.role || 'Customer';
            roleTd.appendChild(roleBadge);

            const statusTd = document.createElement('td');
            const statusWrap = document.createElement('div');
            statusWrap.className = 'flex';
            statusWrap.style.gap = 'var(--space-1)';
            statusWrap.style.flexWrap = 'wrap';

            const activeBadge = document.createElement('span');
            activeBadge.className = `badge ${getStatusBadgeClass(user.isActive ? 'Active' : 'Inactive')}`;
            activeBadge.textContent = user.isActive ? 'Active' : 'Inactive';
            statusWrap.appendChild(activeBadge);

            if (locked) {
                const lockedBadge = document.createElement('span');
                lockedBadge.className = 'badge badge-warning';
                lockedBadge.textContent = 'Locked';
                statusWrap.appendChild(lockedBadge);
            }
            statusTd.appendChild(statusWrap);

            const createdTd = document.createElement('td');
            createdTd.className = 'text-sm text-secondary';
            createdTd.textContent = formatDate(user.createdAt);

            const actTd = document.createElement('td');
            actTd.className = 'table-actions';

            const detailsBtn = document.createElement('button');
            detailsBtn.type = 'button';
            detailsBtn.className = 'btn btn-secondary btn-sm';
            detailsBtn.textContent = 'Details';
            detailsBtn.addEventListener('click', () => openDetailsModal(user.userId));

            const toggleStatusBtn = document.createElement('button');
            toggleStatusBtn.type = 'button';
            toggleStatusBtn.className = user.isActive ? 'btn btn-danger btn-sm' : 'btn btn-outline btn-sm';
            toggleStatusBtn.textContent = user.isActive ? 'Deactivate' : 'Activate';

            const nextRole = user.role === 'Admin' ? 'Customer' : 'Admin';
            const roleBtn = document.createElement('button');
            roleBtn.type = 'button';
            roleBtn.className = 'btn btn-secondary btn-sm';
            roleBtn.textContent = nextRole === 'Admin' ? 'Make Admin' : 'Make Customer';

            if (self) {
                toggleStatusBtn.disabled = true;
                toggleStatusBtn.title = SELF_GUARD_TOOLTIP;
                toggleStatusBtn.setAttribute('aria-disabled', 'true');

                roleBtn.disabled = true;
                roleBtn.title = SELF_GUARD_TOOLTIP;
                roleBtn.setAttribute('aria-disabled', 'true');
            } else {
                const nextActive = !user.isActive;
                toggleStatusBtn.addEventListener('click', () => {
                    openConfirmAction({
                        type: 'status',
                        userId: user.userId,
                        isActive: nextActive,
                        title: nextActive ? `Activate User #${user.userId}` : `Deactivate User #${user.userId}`,
                        message: `${nextActive ? 'Activate' : 'Deactivate'} "${user.fullName}" (${user.email})?`,
                        warning: nextActive
                            ? 'Restores sign-in and authenticated API access for this account.'
                            : 'Deactivating immediately invalidates active sessions on their next API request.',
                        submitLabel: nextActive ? 'Activate User' : 'Deactivate User',
                        danger: !nextActive
                    });
                });

                roleBtn.addEventListener('click', () => {
                    openConfirmAction({
                        type: 'role',
                        userId: user.userId,
                        role: nextRole,
                        title: `Change Role to ${nextRole}`,
                        message: `Change role for "${user.fullName}" (${user.email}) from ${user.role} to ${nextRole}?`,
                        warning: 'Role changes take effect immediately for live authorization checks and future logins.',
                        submitLabel: `Set Role: ${nextRole}`,
                        danger: nextRole === 'Customer'
                    });
                });
            }

            actTd.append(detailsBtn, roleBtn, toggleStatusBtn);
            tr.append(idTd, nameTd, emailTd, roleTd, statusTd, createdTd, actTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        tableWrap.appendChild(table);
    };

    const loadUsers = async () => {
        if (activeAbortController) {
            activeAbortController.abort();
        }
        activeAbortController = new AbortController();
        const { signal } = activeAbortController;

        setPageError(null);
        try {
            const paged = await getUsers(
                {
                    searchTerm: queryState.searchTerm || null,
                    role: queryState.role || null,
                    isActive: queryState.isActive,
                    pageNumber: queryState.pageNumber,
                    pageSize: USERS_PAGE_SIZE
                },
                { signal }
            );
            totalBadge.textContent = `${paged.totalCount ?? 0} users`;
            renderUsersTable(paged.items ?? []);
            renderPagination(paginationEl, paged, (targetPage) => {
                queryState = applyAdminUsersFilterUpdate(queryState, { pageNumber: targetPage });
                syncUrl();
                loadUsers();
                window.scrollTo?.({ top: 0, behavior: 'smooth' });
            });
        } catch (err) {
            if (err?.name === 'AbortError' || signal.aborted) return;
            tableWrap.replaceChildren();
            paginationEl?.classList.add('hidden');
            setPageError(formatApiErrorMessage(err, 'Unable to load users directory.'));
        }
    };

    const debouncedSearch = debounce(() => {
        queryState = applyAdminUsersFilterUpdate(queryState, { searchTerm: searchInput.value });
        syncUrl();
        loadUsers();
    }, 350);

    searchInput.addEventListener('input', debouncedSearch);

    roleFilter.addEventListener('change', () => {
        queryState = applyAdminUsersFilterUpdate(queryState, { role: roleFilter.value });
        syncUrl();
        loadUsers();
    });

    statusFilter.addEventListener('change', () => {
        queryState = applyAdminUsersFilterUpdate(queryState, { isActive: statusFilter.value });
        syncUrl();
        loadUsers();
    });

    resetBtn.addEventListener('click', () => {
        debouncedSearch.cancel?.();
        queryState = { searchTerm: '', role: '', isActive: null, pageNumber: 1 };
        syncControlsFromState();
        syncUrl();
        loadUsers();
    });

    ucSubmit.addEventListener('click', async () => {
        if (!pendingAction) return;
        ucAlert.classList.add('hidden');
        ucAlert.textContent = '';

        setButtonLoading(ucSubmit, true, 'Saving...');
        try {
            if (pendingAction.type === 'status') {
                await updateStatus(pendingAction.userId, { isActive: pendingAction.isActive });
                showToast(
                    `User #${pendingAction.userId} ${pendingAction.isActive ? 'activated' : 'deactivated'}.`,
                    'success'
                );
            } else if (pendingAction.type === 'role') {
                await updateRole(pendingAction.userId, { role: pendingAction.role });
                showToast(`User #${pendingAction.userId} role updated to ${pendingAction.role}.`, 'success');
            }
            closeConfirmModal();
            await loadUsers();
        } catch (err) {
            ucAlert.classList.remove('hidden');
            ucAlert.textContent = formatApiErrorMessage(err, 'Unable to update user.');
            showApiError(err, 'Unable to update user.');
        } finally {
            setButtonLoading(ucSubmit, false);
        }
    });

    udClose.addEventListener('click', closeDetailsModal);
    udDone.addEventListener('click', closeDetailsModal);
    detailsBackdrop.addEventListener('click', (e) => {
        if (e.target === detailsBackdrop) closeDetailsModal();
    });

    ucClose.addEventListener('click', closeConfirmModal);
    ucCancel.addEventListener('click', closeConfirmModal);
    confirmBackdrop.addEventListener('click', (e) => {
        if (e.target === confirmBackdrop) closeConfirmModal();
    });

    document.addEventListener('keydown', (e) => {
        if (e.key === 'Escape') {
            if (!confirmBackdrop.classList.contains('hidden')) closeConfirmModal();
            if (!detailsBackdrop.classList.contains('hidden')) closeDetailsModal();
        }
    });

    syncControlsFromState();
    await loadUsers();
}

if (typeof document !== 'undefined') {
    initAdminUsersPage();
}
