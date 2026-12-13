// Run against a local server configured with a disposable SQLite database:
// node tests/api.mjs http://127.0.0.1:5101
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { test } from 'node:test';

if (!process.argv[2]) throw Error('Usage: node tests/api.mjs <local test server URL>');
const server = new URL(process.argv[2]);
assert.ok(['localhost', '127.0.0.1', '[::1]'].includes(server.hostname),
  'Use a loopback address for the test server');

async function request(path, method = 'GET', body, expected) {
  const response = await fetch(new URL('/api/' + path, server), {
    method,
    redirect: 'error',
    signal: AbortSignal.timeout(10000),
    headers: body ? { 'Content-Type': 'application/json' } : {},
    body: JSON.stringify(body),
  });
  const text = await response.text();
  const success = expected ? expected.includes(response.status) : response.ok;
  assert.ok(success, `${method} ${path} returned ${response.status}: ${text.slice(0, 250)}`);
  if (method === 'GET') {
    const rows = JSON.parse(text);
    assert.ok(Array.isArray(rows), path + ' should return a list');
    return rows;
  }
  if (response.status === 201) return JSON.parse(text);
}

async function byId(resource, id) {
  return (await request(resource)).find(row => row.id === id);
}

function fixtures(t) {
  const paths = [];
  t.after(async () => {
    for (const path of paths.reverse()) await request(path, 'DELETE', undefined, [204, 404]);
  });
  return async (resource, data) => {
    const row = await request(resource, 'POST', data, [201]);
    assert.ok(Number.isSafeInteger(row.id));
    paths.push(resource + '/' + row.id);
    return byId(resource, row.id);
  };
}

function utc(value) {
  assert.match(value, /(?:Z|\+00:00)$/, 'Expected UTC timestamp');
  const ms = Date.parse(value);
  assert.ok(Number.isFinite(ms));
  return ms;
}

test('Create, rename, list and remove a group and its word', async t => {
  const name = 'QA-' + randomUUID();
  const create = fixtures(t);
  const group = await create('groups', { name });
  assert.equal(group.name, name);
  const groupPath = 'groups/' + group.id;
  await request(groupPath, 'PUT', { name: name + '-edited' });
  assert.equal((await byId('groups', group.id)).name, name + '-edited');

  const data = { groupId: group.id, term: 'learn ' + name, translation: 'вчитися', example: 'I learn.' };
  const word = await create('words', data);
  assert.equal(word.term, data.term);
  await request(groupPath, 'DELETE', undefined, [409]);
  const wordPath = 'words/' + word.id;
  assert.equal(word.groupId, group.id);
  assert.equal(word.translation, data.translation);
  assert.equal(word.example, data.example);
  assert.ok(utc(word.dueAt) <= Date.now() + 2000, 'New words should be due immediately');

  const edited = { ...data, term: 'study ' + name, translation: 'навчатися', example: 'I study.' };
  await request(wordPath, 'PUT', edited);
  const saved = await byId('words', word.id);
  for (const [key, value] of Object.entries(edited)) assert.equal(saved[key], value);
  await request(wordPath, 'DELETE');
  assert.equal(await byId('words', word.id), undefined);
  await request(groupPath, 'DELETE');
  assert.equal(await byId('groups', group.id), undefined);
});

test('Invalid changes leave persisted data intact', async t => {
  const name = 'QA-' + randomUUID();
  const create = fixtures(t);
  const group = await create('groups', { name });
  const invalid = [400];
  await request('groups', 'POST', { name }, [409]);
  await request('groups/' + group.id, 'PUT', { name: '   ' }, invalid);
  assert.equal((await byId('groups', group.id)).name, name);
  const data = { groupId: group.id, term: name, translation: 'слово', example: '' };
  const word = await create('words', data);
  await request('words', 'POST', data, [409]);
  for (const key of ['term', 'translation']) {
    await request('words/' + word.id, 'PUT', { ...data, [key]: ' ' }, invalid);
  }
  for (const rating of [0, 5]) {
    await request('reviews', 'POST', { wordId: word.id, rating }, invalid);
  }
  assert.deepEqual(await byId('words', word.id), word);
  assert.ok(!(await request('reviews')).some(r => r.wordId === word.id));
});

test('Ratings schedule each word independently and preserve every attempt', async t => {
  const name = 'QA-' + randomUUID();
  const create = fixtures(t);
  const group = await create('groups', { name });
  const words = [];
  for (const rating of [1, 2, 3, 4]) {
    const data = { groupId: group.id, term: name + rating, translation: 'слово', example: '' };
    const word = await create('words', data);
    const start = Date.now();
    await request('reviews', 'POST', { wordId: word.id, rating });
    const updated = await byId('words', word.id);
    const rows = (await request('reviews')).filter(r => r.wordId === word.id);
    assert.equal(rows.length, 1);
    assert.equal(rows[0].rating, rating);
    assert.equal(utc(rows[0].nextDueAt), utc(updated.dueAt));
    const reviewed = utc(rows[0].reviewedAt);
    assert.ok(reviewed >= start - 2000 && reviewed <= Date.now() + 2000);
    const delay = utc(updated.dueAt) - reviewed;
    const days = [0, 1, 3, 7][rating - 1];
    assert.equal(updated.intervalDays, days);
    const expectedMs = days ? days * 86400000 : 600000;
    assert.ok(Math.abs(delay - expectedMs) < 2000, `Rating ${rating} delayed by ${delay} ms`);
    words.push(updated);
  }
  const wordId = words[3].id;
  await request('reviews', 'POST', { wordId, rating: 3 });
  assert.equal((await byId('words', wordId)).intervalDays, 14);
  await request('reviews', 'POST', { wordId, rating: 1 });
  const history = (await request('reviews')).filter(r => r.wordId === wordId);
  assert.deepEqual(history.map(r => r.rating).sort(), [1, 3, 4]);
  assert.ok(utc((await byId('words', wordId)).dueAt) < utc(words[3].dueAt));
  assert.deepEqual(await byId('words', words[0].id), words[0]);
});

test('Import rolls back the entire list on invalid rows or duplicates', async t => {
  const group = await request('groups', 'POST', { name: 'QA-' + randomUUID() }, [201]);
  const importItems = (items, expected) => request('import', 'POST', { groupId: group.id, items }, expected);
  const list = async () => (await request('words')).filter(w => w.groupId === group.id);
  t.after(async () => {
    for (const word of await list()) await request('words/' + word.id, 'DELETE');
    await request('groups/' + group.id, 'DELETE');
  });
  const first = { term: 'Learn', translation: 'вчитися' };
  const second = { term: 'Read', translation: 'читати', example: 'I read.' };
  await importItems([first, null], [400]);
  await importItems([first, { ...first, term: ' learn ' }], [409]);
  assert.deepEqual(await list(), []);
  await importItems([first, second]);
  assert.equal((await list()).length, 2);
  await importItems([{ term: 'test', translation: 'перевірка' }, second], [409]);
  assert.equal((await list()).length, 2);
});

test('Sessions keep independent schedules, reject stale answers and preserve practice history', async t => {
  const create = fixtures(t);
  const group = await create('groups', {name:'QA-'+randomUUID()});
  const w = await create('words', {groupId:group.id,term:'session',translation:'сесія'});
  const config = {groups:[group.id],limit:1,reverse:true,practice:false};
  const read = async () => (await (await fetch(new URL('/api/session',server))).json()).session;
  await request('session','POST',config,[200]);
  const s = await read();
  assert.deepEqual(s.remaining,[w.id]);
  await request('session','POST',config,[409]);
  const answer = {wordId:w.id,rating:4,token:s.token};
  await request('reviews','POST',answer,[201]);
  await request('reviews','POST',answer,[409]);
  assert.equal(await read(),null);
  const scheduled = await byId('words',w.id);
  assert.equal(scheduled.reverseIntervalDays,7);
  assert.equal(scheduled.dueAt,w.dueAt);
  await request('session','POST',config,[400]);
  await request('session','POST',{...config,practice:true},[200]);
  await request('reviews','POST',{...answer,token:(await read()).token,rating:1},[201]);
  assert.deepEqual(await byId('words',w.id),scheduled);
  assert.ok((await request('reviews')).some(r=>r.wordId===w.id && r.reverse && r.practice));
});

test('Context exercises keep SRS unchanged, validate options, retry misses and accept alternatives', async t => {
  const create = fixtures(t);
  const group = await create('groups', {name:'QA-'+randomUUID()});
  const word = await create('words', {groupId:group.id,term:'make progress',translation:'просуватися',
    example:'We can make progress today.',alternatives:'advance; move forward'});
  const list = async () => (await request('exercises')).filter(x=>x.wordId===word.id);
  const start = async (level,extra={}) => {
    await request('exercises','POST',{level,groups:[group.id],limit:1,...extra},[200]);
    return (await list()).find(x=>!x.result);
  };
  await request('exercises','POST',{level:1,limit:1},[400]);
  const first=await start(2);
  assert.equal(first.sentence,'We can ___ today.');
  assert.ok(first.options.includes(word.term));
  assert.equal(new Set(first.options).size,first.options.length);
  await request('exercises/'+first.id,'POST',{answer:'not an option'},[400]);
  await request('exercises/'+first.id,'POST',{answer:first.options.find(v=>v!==word.term)},[200]);
  assert.equal((await list())[0].result,'wrongChoice');
  await request('exercises/'+first.id,'POST',{answer:word.term},[409]);
  assert.equal(await start(3,{mistakes:true}),undefined);
  const retry = await start(2,{mistakes:true});
  await request('exercises/'+retry.id,'POST',{answer:word.term},[200]);
  assert.equal(await start(2,{mistakes:true}),undefined);
  const typed = await start(3);
  await request('exercises/'+typed.id,'POST',{answer:' MOVE  Forward ',hint:true},[200]);
  assert.equal((await list())[0].result,'correct');
  const missed=await start(3,{mistakes:true});
  await request('exercises/'+missed.id,'POST',{answer:''},[200]);
  assert.equal((await list())[0].result,'skipped');
  assert.deepEqual(await byId('words',word.id),word);
});

test('Level 4 mixes groups, keeps hints and self checks, and never mutates SRS',async()=>{
  const before=await request('words');
  const plan={count:4,groups:[1,2],ai:false};
  for(const invalid of [{count:5},{count:1},{count:2,groups:[1]}]){
    await request('writing','POST',invalid,[400]);
  }
  await request('writing','POST',plan,[200]);
  await request('writing','POST',plan,[409]);
  const [pending]=await request('writing');
  assert.equal(new Set(pending.targets.map(t=>t.group)).size,2);
  assert.equal(new Set(pending.targets.map(t=>t.term)).size,4);
  const path='writing/'+pending.id;
  await request(path+'/submit','POST',{text:'  '},[400]);
  const targetId=pending.targets[0].id;
  const answer={text:'Today I need to work overtime.',hints:[targetId]};
  await request(path+'/submit','POST',answer,[200]);
  await request(path+'/submit','POST',answer,[409]);
  await request(path+'/self','POST',{targetId,correct:false},[200]);
  await request(path+'/dispute','POST',{},[400]);
  await request(path,'DELETE',undefined,[409]);
  const [saved]=await request('writing');
  assert.equal(saved.targets[0].hint,true);
  assert.equal(saved.targets[0].selfCheck,false);
  assert.equal(saved.answer,answer.text);
  await request('writing','POST',{count:4,retry:saved.id},[200]);
  const [retry]=await request('writing');
  assert.deepEqual(new Set(retry.targets.map(t=>t.wordId)),new Set(saved.targets.map(t=>t.wordId)));
  await request('writing/'+retry.id,'DELETE',undefined,[204]);
  assert.deepEqual(await request('words'),before);
});

test('Adaptive practice isolates direction, hints and task type', async () => {
  const create = (path,data) => request(path,'POST',data,[201]);
  const group = await create('groups', {name:randomUUID()});
  const make = term => create('words', {groupId:group.id,term,translation:'тест',example:'We '+term+' today.'});
  const a = await make('work'), b = await make('travel');
  await request('reviews','POST',{wordId:a.id,rating:1,reverse:true});
  await request('reviews','POST',{wordId:a.id,rating:4});
  const groups = [group.id];
  for (const reverse of [true,false]) {
    await request('session','POST',{groups,reverse,practice:true,adaptive:true,limit:1});
    const {session} = await (await fetch(new URL('/api/session',server))).json();
    assert.deepEqual(session.remaining,[reverse ? a.id : b.id]);
    await request('session/'+session.token,'DELETE');
  }
  const plan = {groups,level:3,limit:1,adaptive:true};
  await request('exercises','POST',plan);
  const [item] = await request('exercises');
  await request('exercises/'+item.id,'POST',{answer:item.wordId===a.id?a.term:b.term,hint:true});
  const rows = await request('skills');
  const gap = rows.find(r=>r.wordId===item.wordId && r.skill==='gap');
  assert.deepEqual([gap.priority,gap.hints,gap.independent],[70,1,0]);
  assert.ok(rows.some(r=>r.skill==='writing' && r.hints===1 && r.priority===100));
  await request('exercises','POST',plan);
  assert.equal((await request('exercises'))[0].wordId,item.wordId);
  for (const word of [a,b]) await request('words/'+word.id,'DELETE');
  await request('groups/'+group.id,'DELETE');
});

