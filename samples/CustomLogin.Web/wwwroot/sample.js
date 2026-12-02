import { VettaLogin, VettaPasskeys } from '/auth/vetta/client.js';
const $ = id => document.getElementById(id);
const login = new VettaLogin(), passkeys = new VettaPasskeys();
let proof = null, csrf = null, company = null, busy = false;
const messages = {
    session_expired: 'Your session expired. Sign in again.',
    fresh_audkenni_required: 'Use Auðkenni above to enable company access.',
    company_forbidden: 'Your access has ended or this company is unavailable. Refresh the list.',
    company_conflict: 'Access changed or this invitation already exists. Refresh before trying again.',
    company_unavailable: 'The company register is unavailable. Try again or continue as yourself.',
    addon_disabled: 'Enable the company sign-in add-on and application setting to try company access.'
};
function notice(message) { $('status').textContent = message; }
async function run(action) {
    if (busy) return;
    busy = true;
    try { await action(); }
    catch (error) { notice(messages[error.message] || 'The request could not be completed. Retry explicitly or verify again with Auðkenni.'); }
    finally { busy = false; sync(); }
}
function sync() {
    $('start').disabled = busy || !!login.handle;
    $('passkey-login').disabled = busy || !!login.handle;
    $('cancel').disabled = !login.handle;
    $('retry').disabled = busy || !login.handle;
}
async function session() {
    const response = await fetch('/demo/session', {cache: 'no-store'});
    if (!response.ok) throw new Error('session_expired');
    const data = await response.json(); csrf = data.token;
    $('account').hidden = !data.signedIn;
    $('greeting').textContent = data.signedIn ? `Hello, ${data.name}` : '';
    $('chosen').textContent = data.selectedCompany ? `Selected ${data.selectedCompany.name}. Verify current access before business operations.` : '';
    $('companies').hidden = !data.companyAvailable;
    $('company-notice').textContent = messages[data.companyError] || (data.companyError ? 'Company access is unavailable; verify again to retry.' : '');
    if (data.companyAvailable) await choices();
}
async function post(path, body) {
    const response = await fetch('/demo/' + path, {method: 'POST', headers: {'Content-Type': 'application/json', 'X-Vetta-CSRF': csrf}, body: JSON.stringify(body)});
    const data = await response.json();
    if (!response.ok) throw new Error(data.error || 'unavailable');
    return data.value;
}
const call = body => post('company', body);
function button(label, action) {
    const element = document.createElement('button'); element.type = 'button'; element.textContent = label;
    element.onclick = () => run(action); return element;
}
function row(text) { const li = document.createElement('li'); li.textContent = text; return li; }
async function completed(result, handle) {
    notice(result.state);
    if (result.state !== 'Completed') return;
    proof = handle;
    $('passkeys').hidden = !proof;
    $('keys').replaceChildren(); $('chosen').textContent = ''; $('access').hidden = true;
    // Authentication changes the antiforgery identity: refresh both clients' tokens.
    login.token = null; passkeys.token = null;
    await session();
}
async function poll() { const handle = login.handle; await completed(await login.wait(), handle); }
$('login').onsubmit = event => { event.preventDefault(); run(async () => {
    proof = null; $('passkeys').hidden = true;
    const result = await login.start({method: Number($('method').value), phoneNumberOrSsn: $('identifier').value});
    $('identifier').value = ''; notice(result.state);
    if (result.state === 'Started') { $('challenge').textContent = `Confirm code: ${result.challenge}`; sync(); await poll(); }
}); };
$('retry').onclick = () => run(poll);
// Cancellation remains available while polling; the SDK owns the race with completion.
$('cancel').onclick = async () => { try { notice((await login.cancel()).state); } catch { notice('Cancellation could not be confirmed. Check again.'); } sync(); };
$('passkey-login').onclick = () => run(async () => completed(await passkeys.authenticate(), null));
$('register').onclick = () => run(async () => { const result = await passkeys.register(proof); notice(result.state === 'Registered' ? 'Passkey added. You can use it on your next visit.' : 'Verify again with Auðkenni to add a passkey.'); });
async function listKeys() {
    const result = await passkeys.list(proof);
    if (result.state !== 'PasskeyList') throw new Error('session_expired');
    $('keys').replaceChildren(...result.passkeys.map(key => {
        const li = row(`Created ${new Date(key.createdAt).toLocaleString()} `);
        li.append(button('Remove', async () => { if (!confirm('Remove this passkey?')) return; const removed = await passkeys.remove(proof, key.id); if (removed.state !== 'PasskeyList') throw new Error('session_expired'); await listKeys(); })); return li;
    }));
}
$('list').onclick = () => run(listKeys);
async function choices() {
    const result = await call({action: 'choices'});
    $('registry').textContent = result.registryUnavailable ? messages.company_unavailable : '';
    $('invitations').replaceChildren(...result.invitations.map(invitation => {
        const li = row(`${invitation.name} — ${invitation.role} `);
        for (const accept of [true, false]) li.append(button(accept ? 'Accept' : 'Decline', async () => { await call({action:'answer', accessId:invitation.id, accept}); await choices(); }));
        return li;
    }));
    $('choices').replaceChildren(...result.companies.map(item => {
        const li = row(`${item.name} — ${item.role} `);
        li.append(button('Choose', async () => { $('chosen').textContent = ''; const chosen = await call({action:'choose', company:item.nationalId}); $('chosen').textContent = `Selected ${chosen.name} (${chosen.role}). Your application must enforce its own permissions.`; }));
        if (item.canManage) li.append(button('View access', () => access(item.nationalId))); return li;
    }));
}
async function access(id) {
    const result = await call({action:'access', company:id}); company = id;
    $('access').hidden = false; $('access-title').textContent = `Access to ${result.name}`;
    const manage = ['manager', 'procuration_holder'].includes(result.yourRole);
    $('invite').hidden = !manage;
    $('people').replaceChildren(...result.people.map(person => {
        const li = row(`${person.name || person.nationalId} — ${person.role}, ${person.status}; expires ${person.expiresUtc || 'never'} `);
        if (manage && person.accessId && person.revision) {
            const role = document.createElement('select');
            for (const value of ['member','manager']) { const option = document.createElement('option'); option.value = value; option.textContent = value; role.append(option); }
            role.value = person.role; role.setAttribute('aria-label', 'Role');
            const date = document.createElement('input'); date.type = 'date'; date.value = person.expiresUtc?.slice(0,10) || ''; date.setAttribute('aria-label','Expiry date UTC');
            li.append(role, date, button('Save', async () => { await call({action:'change', company:id, accessId:person.accessId, revision:person.revision, role:role.value, expiresUtc:expiry(date.value)}); await access(id); }));
        }
        if (person.removable && person.accessId && person.revision) li.append(button('Remove access', async () => { if (!confirm('Remove this access?')) return; await call({action:'remove', accessId:person.accessId, revision:person.revision}); $('access').hidden = true; await choices(); }));
        return li;
    }));
}
const expiry = value => value ? value + 'T00:00:00Z' : null;
$('invite').onsubmit = event => { event.preventDefault(); run(async () => { const data = new FormData(event.target); await call({action:'invite', company, kennitala:data.get('kennitala'), role:data.get('role'), expiresUtc:expiry(data.get('expires')), email:data.get('email') || null}); event.target.reset(); await access(company); notice('Invitation sent. The person must accept it on their next sign-in.'); }); };
$('refresh').onclick = () => run(async () => { $('access').hidden = true; $('chosen').textContent = ''; await choices(); });
$('person').onclick = () => run(async () => { await call({action:'person'}); $('chosen').textContent = 'Continuing as yourself.'; $('access').hidden = true; });
$('logout').onclick = () => run(async () => { await post('logout', {}); location.reload(); });
run(session);
