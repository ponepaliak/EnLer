const {chromium} = require("playwright");
const assert = require("node:assert/strict");
async function verify() {
  const base = process.argv[2];
  const browser = await chromium.launch({channel:"chrome"});
  let mobile; try {
    const pc = await browser.newPage();
    await pc.goto(base);
    await pc.locator("mobile-panel summary").click();
    await pc.locator("mobile-panel select").selectOption("127.0.0.1");
    await pc.getByText("Увімкнути доступ",{exact:true}).click();
    await pc.getByText("Створити QR-код",{exact:true}).click({timeout:12000});
    const field = pc.locator("mobile-panel input");
    await field.waitFor({timeout:5000});
    const link = await field.inputValue();
    const origin = new URL(link).origin;
    assert.equal(origin,"http://127.0.0.1:5191");
    assert.equal((await fetch(origin+"/api/words")).status,401);
    mobile = await chromium.launchPersistentContext("",{channel:"chrome",viewport:{width:390,height:844},isMobile:true}); const phone = await mobile.newPage();
    phone.setDefaultTimeout(7000);
    phone.on("pageerror",e=>console.error(e.message));
    await phone.goto(link);
    await phone.locator("install-phone dialog[open]").waitFor();
    assert.equal(phone.url(),origin+"/");
    const manifest=await phone.request.get(origin+"/manifest.webmanifest");
    assert.equal((await manifest.json()).display,"standalone");
    for(const size of [192,512]) assert.equal((await phone.request.get(origin+"/icon-"+size+".png")).headers()["content-type"],"image/png");
    const devtools = await phone.context().newCDPSession(phone);
    const {installabilityErrors} = await devtools.send("Page.getInstallabilityErrors");
    assert.deepEqual(installabilityErrors,[]);
    await phone.getByText("Не зараз",{exact:true}).click();
    await phone.getByText("Почати повторення",{exact:true}).waitFor();
    assert.equal(await phone.locator("backup-panel,mobile-panel").count(),0);
    for(const path of ["backups","mobile","ai/settings"]) {
      assert.equal((await phone.request.get(origin+"/api/"+path)).status(),404);
    }
    const replay = await phone.request.post(origin+"/pair",{headers:{Origin:origin,"X-Invite":link.split("=")[1]}});
    assert.equal(replay.status(),401);
    await phone.reload();
    await phone.getByText("Почати повторення",{exact:true}).waitFor();
    await phone.getByText("Почати повторення",{exact:true}).click();
    await phone.getByText("Показати переклад",{exact:true}).waitFor();
    assert.ok((await (await fetch(base+"/api/session")).json()).session);
    await pc.getByText("Оновити стан",{exact:true}).click();
    await pc.getByText(/Телефон прив’язано/).waitFor();
    await pc.getByText(/Скасувати запрошення/).click();
    await pc.getByText(/Очікуємо підключення/).waitFor();
    assert.equal((await phone.request.get(origin+"/api/words")).status(),401);
    await pc.getByText("Вимкнути доступ",{exact:true}).click();
    await pc.getByText("Увімкнути доступ",{exact:true}).waitFor();
    console.log("HTTP loopback, QR pairing, manifest, client, isolation, revocation and stop verified.");
  } finally { await mobile?.close(); await browser.close(); }
}
verify().catch(e=>{console.error(e);process.exitCode=1});

