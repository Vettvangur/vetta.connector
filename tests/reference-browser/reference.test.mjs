import test from 'node:test';
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
const {chromium} = await import(process.env.PLAYWRIGHT_MODULE || 'playwright');

test('reference UI completes passkeys/company flow and handles cancellation, expiry and revoked access', async () => {
    const browser = await chromium.launch({headless:true, ...(process.env.PLAYWRIGHT_CHANNEL ? {channel:process.env.PLAYWRIGHT_CHANNEL} : {})});
    try {
        const page = await browser.newPage();
        const errors = []; page.on('pageerror', e => errors.push(e.message));
        page.on('dialog', dialog => dialog.accept());
        await page.addInitScript(() => {
            Object.defineProperty(window, 'PublicKeyCredential', {value:{parseCreationOptionsFromJSON:x=>x, parseRequestOptionsFromJSON:x=>x}});
            Object.defineProperty(navigator, 'credentials', {value:{create:async()=>({toJSON:()=>({id:'key'})}), get:async()=>({toJSON:()=>({id:'key'})})}});
        });
        let signedIn = false, pending = false, revoked = false, expired = false, starts = 0, key = true, invited = true;
        const calls = [];
        await page.route('https://customer.example/**', async route => {
            const path = new URL(route.request().url()).pathname;
            const body = route.request().postDataJSON();
            const reply = (json, status=200) => route.fulfill({status, contentType:'application/json', body:JSON.stringify(json)});
            if (path === '/auth/vetta/client.js') return route.fulfill({contentType:'text/javascript',body:await readFile(new URL('../../src/Vetta.Connector.AspNetCore/vetta-login.js',import.meta.url),'utf8')});
            if (path.startsWith('/auth/vetta/')) {
                calls.push(path);
                if (path.endsWith('/session')) return reply({token:'csrf'});
                if (path.endsWith('/start')) { starts++; return reply({state:'Started',handle:'A'.repeat(64),challenge:'1234'}); }
                if (path.endsWith('/status')) { if (pending) return reply({state:'Unavailable'}); signedIn=true; return reply({state:'Completed',redirect:'/'}); }
                if (path.endsWith('/cancel')) return reply({state:'Cancelled'});
                if (path.endsWith('/options')) return reply({state:'Options',handle:'B'.repeat(64),optionsJson:'{}'});
                if (path.endsWith('/finish')) return reply({state:'Registered'});
                if (path.endsWith('/manage')) {
                    if (expired) return reply({state:'Unavailable'});
                    if (body.credentialId) key=false;
                    return reply({state:'PasskeyList',passkeys:key?[{id:'key',createdAt:'2026-12-02T00:00:00Z'}]:[]});
                }
            }
            if (path === '/demo/session') return reply({token:'csrf',signedIn,name:'Sample Person',companyAvailable:signedIn});
            if (path === '/demo/company') {
                calls.push(body.action);
                if (body.action === 'choices') return reply({value:{companies:[{name:'Company',nationalId:'5501692829',role:'manager',canManage:true}],invitations:invited?[{id:'11111111-1111-4111-8111-111111111111',name:'Company',role:'member'}]:[],registryUnavailable:false}});
                if (body.action === 'answer') { invited=false; return reply({value:{}}); }
                if (body.action === 'access') return reply({value:{name:'Company',yourRole:'manager',people:[{accessId:'22222222-2222-4222-8222-222222222222',revision:'33333333-3333-4333-8333-333333333333',name:'Member',role:'member',status:'Active',removable:true}]}});
                if (['invite','change','remove'].includes(body.action)) return reply({value:true});
                if (body.action === 'choose') return revoked ? reply({error:'company_forbidden'},400) : reply({value:{name:'Company',role:'manager'}});
            }
            const file = path === '/' ? 'index.html' : path.slice(1);
            if (['index.html','sample.js','sample.css'].includes(file)) return route.fulfill({contentType:file.endsWith('.js')?'text/javascript':file.endsWith('.css')?'text/css':'text/html',body:await readFile(new URL('../../samples/CustomLogin.Web/wwwroot/'+file,import.meta.url),'utf8')});
            return route.fulfill({status:404,body:''});
        });
        await page.goto('https://customer.example/');
        await page.locator('#identifier').fill('1234567890');
        await page.locator('#start').click();
        await page.locator('#passkeys').waitFor({state:'visible'});
        await page.locator('#register').click();
        await page.waitForFunction(()=>document.querySelector('#status').textContent.startsWith('Passkey added'));
        await page.locator('#list').click(); await page.locator('#keys button').waitFor();
        await page.locator('#keys button').click();
        await page.waitForFunction(()=>document.querySelector('#keys').children.length===0);
        await page.getByRole('button',{name:'Choose',exact:true}).click();
        await page.waitForFunction(()=>document.querySelector('#chosen').textContent.includes('Company'));
        await page.getByRole('button',{name:'Accept',exact:true}).click();
        await page.waitForFunction(()=>document.querySelector('#invitations').children.length===0);
        await page.getByRole('button',{name:'View access',exact:true}).click();
        await page.locator('#invite').waitFor({state:'visible'});
        await page.locator('#invite input[name=kennitala]').fill('1234567890');
        await page.getByRole('button',{name:'Send invitation',exact:true}).click();
        await page.waitForFunction(()=>document.querySelector('#status').textContent.startsWith('Invitation sent'));
        await page.locator('#people select').selectOption('manager');
        await page.getByRole('button',{name:'Save',exact:true}).click();
        await page.waitForFunction(()=>document.querySelector('#people select').value==='member');
        await page.getByRole('button',{name:'Remove access',exact:true}).click();
        await page.locator('#access').waitFor({state:'hidden'});
        for (const action of ['answer','invite','change','remove']) assert.ok(calls.includes(action));
        revoked=true;
        await page.getByRole('button',{name:'Choose',exact:true}).click();
        await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('access has ended'));
        assert.equal(await page.locator('#chosen').textContent(),'');
        expired=true;
        await page.locator('#list').click();
        await page.waitForFunction(()=>document.querySelector('#status').textContent.includes('session expired'));
        pending=true;
        await page.locator('#identifier').fill('1234567890'); await page.locator('#start').click();
        await page.waitForFunction(()=>!document.querySelector('#retry').disabled);
        await page.locator('#cancel').click();
        await page.waitForFunction(()=>!document.querySelector('#start').disabled);
        assert.equal(starts,2);
        assert.equal(calls.filter(x=>x==='/auth/vetta/cancel').length,1);
        assert.deepEqual(errors,[]);
    } finally { await browser.close(); }
});
