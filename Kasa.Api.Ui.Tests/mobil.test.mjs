import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { spawnSync } from 'node:child_process';
import { runInNewContext } from 'node:vm';

const kaynak = dosya => readFile(new URL(`../Kasa.Api/wwwroot/${dosya}`, import.meta.url), 'utf8');
const m = await import(new URL('../Kasa.Api/wwwroot/m/mobil-cekirdek.js', import.meta.url));
const ui = await import(new URL('../Kasa.Api/wwwroot/ui-core.js', import.meta.url));

test('telefonda yazılan tutar Türkçe binlik noktasıyla doğru kuruşa çevrilir', () => {
  assert.equal(m.tutarCoz('1500'), 150000);
  assert.equal(m.tutarCoz('1.500'), 150000);
  assert.equal(m.tutarCoz('1.500.000'), 150000000);
  assert.equal(m.tutarCoz('1.500,50'), 150050);
  assert.equal(m.tutarCoz('1500,5'), 150050);
  assert.equal(m.tutarCoz('1500.50'), 150050);
  assert.equal(m.tutarCoz('0,05'), 5);
  assert.equal(m.tutarCoz(' 2.450,00 ₺ '), 245000);
  assert.equal(m.tutarCoz('0', { sifirOlabilir: true }), 0);
});

test('belirsiz ya da hatalı tutar sessizce yuvarlanmaz, hata verir', () => {
  for (const girdi of ['', '1,500', '1,2,3', '15.00.0', '1.50.000,00', '12,345', 'abc', '-5', '0', '0.500', '0.050', '0.500,00']) {
    assert.throws(() => m.tutarCoz(girdi), Error, girdi);
  }
  assert.throws(() => m.tutarCoz('1000000000000'), /çok büyük/);
});

test('tutarlar Türkçe biçimde ve işaretle yazılır', () => {
  assert.equal(m.tl(1308800), '1.308.800,00 ₺');
  assert.equal(m.imzali(47750), '+47.750,00 ₺');
  assert.equal(m.imzali(-4200), '−4.200,00 ₺');
  assert.equal(m.imzali(-0.001), '0,00 ₺');
  assert.equal(m.isaretSinifi(-0.004), 'notr');
  assert.equal(m.isaretSinifi(12), 'arti');
  assert.equal(m.isaretSinifi(-12), 'eksi');
});

test('dönem adları ay içinde, ay sınırında ve tek günde doğru', () => {
  assert.equal(m.donemAdi({ start: '2026-09-21', end: '2026-09-27' }), '21–27 Eylül 2026');
  assert.equal(m.donemAdi({ start: '2026-08-31', end: '2026-08-31' }), '31 Ağustos 2026');
  assert.equal(m.donemAdi({ start: '2026-12-28', end: '2027-01-03' }), '28 Ara 2026 – 3 Oca 2027');
  assert.equal(m.donemKisa({ start: '2026-09-21', end: '2026-09-26' }), '21–26 Eylül');
  assert.equal(m.bolunmusMu({ start: '2026-09-21', end: '2026-09-27' }), false);
  assert.equal(m.bolunmusMu({ start: '2026-09-01', end: '2026-09-06' }), true);
  assert.equal(m.bolunmusMu({ start: '2026-08-31', end: '2026-08-31' }), true);
  assert.equal(m.bolunmusMu({ start: '2026-09-21', end: '2026-09-26' }), false, 'bugünle kesilen açık dönem');
  assert.equal(m.bolunmusMu({ start: '2026-04-15', end: '2026-04-19' }), false, 'takip başlangıcındaki ilk dönem');
  assert.equal(m.bolunmusMu({ start: '2026-05-25', end: '2026-05-31' }), false, 'pazar günü biten ay sonu');
  assert.equal(m.uzunTarih('2026-09-26'), '26 Eylül Cumartesi');
  assert.equal(m.gunEkle('2026-03-01', -1), '2026-02-28');
  assert.equal(m.gunFarki('2026-09-26', '2026-10-05'), 9);
});

test('masaüstü bildirim adresleri telefon ekranlarına çevrilir', () => {
  assert.deepEqual(m.rotaCoz('#cards/3'), { ekran: 'kartlar', id: 3 });
  assert.deepEqual(m.rotaCoz('#loans/12'), { ekran: 'krediler', id: 12 });
  assert.deepEqual(m.rotaCoz('#notifications'), { ekran: 'bildirimler', id: null });
  assert.deepEqual(m.rotaCoz('#home'), { ekran: 'panel', id: null });
  assert.deepEqual(m.rotaCoz(''), { ekran: 'panel', id: null });
  assert.deepEqual(m.rotaCoz('#islem/0'), { ekran: 'islem', id: null });
});

test('işlemler gün gün, en yeni önce ve kuruş toplamıyla gruplanır', () => {
  const gruplar = m.gunlereAyir([
    { id: 1, tarih: '2026-09-24', tutarTl: 0.1, kanal: 'MEZAT' },
    { id: 2, tarih: '2026-09-25', tutarTl: 100, kanal: 'TOPTAN' },
    { id: 3, tarih: '2026-09-24', tutarTl: 0.2, kanal: 'MEZAT' },
  ]);
  assert.deepEqual(
    gruplar.map(g => [g.tarih, g.toplam, g.islemler.map(i => i.id)]),
    [
      ['2026-09-25', 100, [2]],
      ['2026-09-24', 0.3, [3, 1]],
    ]
  );
});

test('işlem araması Türkçe büyük/küçük harfe duyarsız, kanal ve tip filtreleri birlikte çalışır', () => {
  const islem = { cari: 'İSTANBUL KARGO', not: 'Irsaliye', kanal: 'MEZAT', tip: 'Cari' };
  assert.equal(m.islemEslesir(islem, { ara: 'istanbul' }), true);
  assert.equal(m.islemEslesir(islem, { ara: 'ırsaliye' }), true);
  assert.equal(m.islemEslesir(islem, { kanal: 'TOPTAN' }), false);
  assert.equal(m.islemEslesir(islem, { tip: 'SabitGider' }), false);
  assert.equal(m.islemEslesir(islem, { ara: 'kargo', kanal: 'MEZAT', tip: 'Cari' }), true);
  const ortak = { cari: 'Kira', kanal: 'MEZAT / TOPTAN', tip: 'SabitGider' };
  assert.equal(m.islemEslesir(ortak, { kanal: 'MEZAT' }), true, 'birden çok kanala bölünen gider');
  assert.equal(m.islemEslesir(ortak, { kanal: 'TOPTAN' }), true);
  assert.equal(m.islemEslesir(ortak, { kanal: 'PERAKENDE' }), false);
});

async function mobilIslemEkranlari(api, { sabit = true } = {}) {
  const kod = await kaynak('m/app.js');
  const bas = kod.indexOf('function islemAraligi(');
  const son = kod.indexOf('EKRANLAR.kartlar =', bas);
  assert.ok(bas >= 0 && son > bas);
  const h = (tag, props = {}, ...items) => {
    const node = {
      tag,
      props,
      children: items.flat(Infinity).filter(x => x != null && x !== false),
      listeners: {},
      value: props.value ?? '',
      hidden: props.hidden ?? false,
      disabled: false,
      metin: items
        .flat(Infinity)
        .filter(x => typeof x === 'string')
        .join(''),
      get textContent() {
        return (
          this.metin +
          this.children
            .filter(x => typeof x === 'object')
            .map(x => x.textContent)
            .join('')
        );
      },
      set textContent(value) {
        this.metin = String(value);
        this.children = [];
      },
      addEventListener(name, fn) {
        this.listeners[name] = fn;
      },
      setAttribute(name, value) {
        this.props[name] = value;
      },
      replaceChildren(...children) {
        this.children = children.flat(Infinity).filter(x => x != null && x !== false);
        this.metin = '';
      },
      find(predicate) {
        return predicate(this)
          ? this
          : this.children
              .filter(x => x && typeof x === 'object')
              .map(x => x.find(predicate))
              .find(Boolean);
      },
    };
    for (const [key, fn] of Object.entries(props))
      if (key.startsWith('on') && typeof fn === 'function') node.listeners[key.slice(2).toLowerCase()] = fn;
    return node;
  };
  const durum = { islemOnbellek: [], islemFiltre: { ara: '', kanal: 'Tümü', tip: 'Tümü' }, islemBaslangic: null };
  const context = {
    URLSearchParams,
    EKRANLAR: {},
    durum,
    api: async yol => api(yol),
    h,
    ikon: () => h('span'),
    isoGun: () => '2026-09-26',
    ayKaydir: (ay, adet) => {
      const tarih = new Date(`${ay}-01T00:00:00Z`);
      tarih.setUTCMonth(tarih.getUTCMonth() + adet);
      return tarih.toISOString().slice(0, 7);
    },
    gunEkle: m.gunEkle,
    kisaTarih: tarih => tarih,
    uzunTarih: tarih => tarih,
    tamTarih: tarih => tarih,
    tl: tutar => `${tutar} ₺`,
    imzali: tutar => String(tutar),
    gunlereAyir: m.gunlereAyir,
    islemEslesir: m.islemEslesir,
    tipAdi: m.tipAdi,
    giderTuruAdi: ui.giderTuruAdi,
    kanalRengi: () => ({ r: '#123456' }),
    kanalRozet: kanal => h('span', {}, kanal),
    okIsareti: () => h('span'),
    ORTAK: m.ORTAK,
    git: () => {},
    editorMu: () => false,
    sekmeyeGit: () => {},
  };
  runInNewContext(kod.slice(bas, son), context);
  const ekran = sabit ? { bas: '2026-09-01', son: '2026-09-26' } : {};
  return { context, durum, ekran };
}

const islemSatiri = (id, tarih, cari) => ({ id, tarih, cari, kanal: 'MEZAT', tip: 'Cari', tutarTl: id, not: null });

test('mobil işlemler imleçle 100 kayıtlık sayfalar okur; yerel filtre ve toplamı eksik liste olarak işaretler', async () => {
  const istekler = [];
  let deneme = 0;
  const { context, durum, ekran } = await mobilIslemEkranlari(yol => {
    if (yol === '/api/kanallar') return [{ ad: 'MEZAT' }];
    const q = new URL(yol, 'https://kasa.test');
    assert.equal(q.pathname, '/api/islemler/sayfa');
    assert.equal(q.searchParams.get('limit'), '100');
    istekler.push(q);
    if (q.searchParams.has('imlec')) {
      deneme++;
      if (deneme === 1) throw new Error('Bağlantı kesildi');
      return { kayitlar: [islemSatiri(1, '2026-09-19', 'Kargo')], sonrakiImlec: null, devamVar: false };
    }
    return {
      kayitlar: [islemSatiri(3, '2026-09-21', 'Kargo'), islemSatiri(2, '2026-09-20', 'Kira')],
      sonrakiImlec: '20260920-2',
      devamVar: true,
    };
  });
  const kok = await context.EKRANLAR.islemler(ekran, () => true);
  const ozet = kok.find(n => n.props.class === 'alt-yazi num');
  const kapsam = kok.find(n => n.props.role === 'status');
  const arama = kok.find(n => n.props['aria-label'] === 'İşlemlerde ara');
  const daha = kok.find(n => n.tag === 'button' && n.textContent === 'Daha eski işlemleri yükle');
  assert.match(ozet.textContent, /Yüklenen 2 işlemden 2 eşleşme · görünen toplam/);
  assert.equal(kapsam.hidden, false);
  arama.value = 'kargo';
  arama.listeners.input();
  assert.match(ozet.textContent, /Yüklenen 2 işlemden 1 eşleşme · görünen toplam 3 ₺/);
  await daha.listeners.click();
  assert.equal(daha.disabled, false, 'hata sonrası düğme yeniden kullanılabilir');
  assert.match(kok.find(n => n.props.role === 'alert').textContent, /Bağlantı kesildi/);
  assert.match(ozet.textContent, /Yüklenen 2 işlemden 1 eşleşme/);
  await daha.listeners.click();
  assert.equal(istekler.length, 3);
  assert.equal(istekler[1].searchParams.get('imlec'), '20260920-2');
  assert.equal(istekler[2].searchParams.get('imlec'), '20260920-2', 'hata sonrası aynı sayfa yeniden denenir');
  assert.equal(kapsam.hidden, true);
  assert.equal(daha.hidden, true);
  assert.match(ozet.textContent, /^2 işlem · toplam 4 ₺/);
  assert.deepEqual(
    Array.from(durum.islemOnbellek, i => i.id),
    [3, 2, 1]
  );
});

test('mobil işlemler aralık bittiğinde önceki ayı açar ve o ayın kalan sayfalarında aynı aralığı korur', async () => {
  const istekler = [];
  const { context, durum, ekran } = await mobilIslemEkranlari(
    yol => {
      if (yol === '/api/kanallar') return [];
      const q = new URL(yol, 'https://kasa.test');
      istekler.push(q);
      if (istekler.length === 1) return { kayitlar: [islemSatiri(3, '2026-09-20', 'Yeni')], sonrakiImlec: null, devamVar: false };
      if (istekler.length === 2) return { kayitlar: [islemSatiri(2, '2026-07-20', 'Eski')], sonrakiImlec: '20260720-2', devamVar: true };
      return { kayitlar: [islemSatiri(1, '2026-07-19', 'Daha eski')], sonrakiImlec: null, devamVar: false };
    },
    { sabit: false }
  );
  const kok = await context.EKRANLAR.islemler(ekran, () => true);
  const daha = kok.find(n => n.tag === 'button' && n.textContent === 'Daha eski işlemleri yükle');
  const ozet = kok.find(n => n.props.class === 'alt-yazi num');
  assert.equal(daha.hidden, false);
  await daha.listeners.click();
  assert.equal(durum.islemBaslangic, '2026-07-01');
  assert.equal(istekler[1].searchParams.get('baslangic'), '2026-07-01');
  assert.equal(istekler[1].searchParams.get('bitis'), '2026-07-31');
  assert.match(ozet.textContent, /Yüklenen 2 işlemden 2 eşleşme/);
  await daha.listeners.click();
  assert.equal(istekler[2].searchParams.get('baslangic'), '2026-07-01');
  assert.equal(istekler[2].searchParams.get('bitis'), '2026-07-31');
  assert.equal(istekler[2].searchParams.get('imlec'), '20260720-2');
  assert.match(ozet.textContent, /^3 işlem · toplam 6 ₺ · 2026-07-01 – 2026-09-26/);
  assert.deepEqual(
    Array.from(durum.islemOnbellek, i => i.id),
    [3, 2, 1]
  );
});

test('mobil işlem derin bağlantısı önbellek dışındaki kaydı tekil uçtan açar; bulunamayanı açıkça söyler', async () => {
  const istekler = [];
  const { context, durum } = await mobilIslemEkranlari(yol => {
    istekler.push(yol);
    if (yol === '/api/islemler/42') return islemSatiri(42, '2024-01-01', 'Eski gider');
    throw Object.assign(new Error('Bulunamadı'), { status: 404 });
  });
  const ilk = await context.EKRANLAR.islem({ id: 42 }, () => true);
  assert.match(ilk.textContent, /Eski gider/);
  assert.deepEqual(istekler, ['/api/islemler/42']);
  assert.deepEqual(
    Array.from(durum.islemOnbellek, i => i.id),
    [42]
  );
  await context.EKRANLAR.islem({ id: 42 }, () => true);
  assert.deepEqual(istekler, ['/api/islemler/42'], 'önbellekteki işlem yeniden istenmez');
  const kayip = await context.EKRANLAR.islem({ id: 99 }, () => true);
  assert.match(kayip.textContent, /Bu işlem bulunamadı/);
  assert.deepEqual(istekler, ['/api/islemler/42', '/api/islemler/99']);
});

test('gider tipi adları masaüstüyle aynı, bilinmeyen kanal sabit bir renk alır', () => {
  assert.equal(m.tipAdi('Cari'), 'Diğer gider');
  assert.equal(m.tipAdi('SabitGider'), 'Sabit gider');
  assert.deepEqual(m.kanalRengi('mezat'), m.kanalRengi('MEZAT'));
  assert.deepEqual(m.kanalRengi('Yeni kanal'), m.kanalRengi('Yeni kanal'));
  assert.match(m.kanalRengi('Dağılım bekliyor').r, /^#[0-9A-F]{6}$/);
});

test('iPhone ve iPad iOS görünümünü, diğer cihazlar Android görünümünü alır', () => {
  assert.equal(m.platformBul('Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X)'), 'ios');
  assert.equal(m.platformBul('Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7)', 5), 'ios');
  assert.equal(m.platformBul('Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7)', 0), 'android');
  assert.equal(m.platformBul('Mozilla/5.0 (Linux; Android 15; Pixel 9)'), 'android');
});

test('grafik yolları kutunun içinde kalır', () => {
  const y = m.cizgiYolu([10, 30, 20], 100, 50, 5);
  assert.equal(y.noktalar.length, 3);
  for (const [x, yy] of y.noktalar) {
    assert.ok(x >= 5 && x <= 95);
    assert.ok(yy >= 5 && yy <= 45);
  }
  assert.deepEqual(m.cizgiYolu([], 100, 50, 5).noktalar, []);
  const o = m.cubukOlcek([300, -100]);
  assert.equal(o.ust + o.alt, 100);
});

test('telefon arayüzünün modülleri ES modülü olarak ayrıştırılır ve kullandığı ikonlar sprite içinde var', async () => {
  for (const dosya of ['m/app.js', 'm/mobil-cekirdek.js']) {
    const sonuc = spawnSync(process.execPath, ['--input-type=module', '--check'], { input: await kaynak(dosya), encoding: 'utf8' });
    assert.equal(sonuc.status, 0, `${dosya}: ${sonuc.stderr}`);
  }
  const app = await kaynak('m/app.js');
  const sprite = await kaynak('m/icons.svg');
  const kimlikler = new Set([...sprite.matchAll(/<symbol id="([^"]+)"/g)].map(x => x[1]));
  // Kaynak biçimden bağımsız okunur: çağrı bağımsız değişkenleri ve dizi öğeleri satırlara bölünmüş olabilir (Prettier).
  const ikonlar = [...app.matchAll(/ikon\(\s*'([a-z_]+)'/g)].map(x => x[1]);
  assert.ok(ikonlar.length > 0, 'ikon() çağrıları okunamadı');
  for (const ad of ikonlar) assert.ok(kimlikler.has(ad), `ikon eksik: ${ad}`);
  const sekmeler = app.match(/const SEKMELER = (\[[\s\S]*?\]);/)[1];
  const sekmeIkonlari = [...sekmeler.matchAll(/\[\s*'[a-z]+',\s*'([a-z_]+)',\s*'[^']+',?\s*\]/g)].map(x => x[1]);
  assert.ok(sekmeIkonlari.length > 0, 'SEKMELER okunamadı');
  for (const ad of sekmeIkonlari) {
    assert.ok(kimlikler.has(ad), `sekme ikonu eksik: ${ad}`);
    assert.ok(kimlikler.has(`${ad}-fill`), `dolu sekme ikonu eksik: ${ad}`);
  }
  for (const ad of [
    'lock',
    'edit_calendar',
    'error',
    'check_circle',
    'keyboard_arrow_up',
    'keyboard_arrow_down',
    'monitoring',
    'desktop_windows',
  ])
    assert.ok(kimlikler.has(ad), `ikon eksik: ${ad}`);
});

test('telefon sayfası CSP ile uyumlu: satır içi betik yok, yalnız aynı kökten kaynak', async () => {
  const html = await kaynak('m/index.html');
  assert.doesNotMatch(html, /<script(?![^>]*\bsrc=)[^>]*>/);
  assert.doesNotMatch(html, /\son[a-z]+=/i);
  for (const [, adres] of html.matchAll(/(?:src|href)="([^"]+)"/g)) assert.match(adres, /^\//, adres);
  assert.match(html, /viewport-fit=cover/);
});

function yonlendir({ kaba = true, en = 390, boy = 844, secim = null, hash = '', search = '' } = {}) {
  const olaylar = {};
  const eklenen = [];
  const depo = new Map(secim ? [['kasa.gorunum', secim]] : []);
  const pencere = {
    matchMedia: q => ({ matches: q === '(pointer: coarse)' && kaba }),
    screen: { width: en, height: boy },
    localStorage: { getItem: k => depo.get(k) ?? null, removeItem: k => depo.delete(k) },
    location: {
      hash,
      search,
      href: '/',
      replace(u) {
        this.gidilen = u;
      },
    },
    document: {
      addEventListener: (ad, fn) => {
        olaylar[ad] = fn;
      },
      querySelector: () => ({ insertBefore: d => eklenen.push(d) }),
      getElementById: id => ({ id, parentNode: { insertBefore: d => eklenen.push(d) }, nextSibling: null }),
      createElement: () => ({
        addEventListener(ad, fn) {
          this.tik = fn;
        },
      }),
    },
  };
  pencere.window = pencere;
  return { pencere, olaylar, eklenen, depo };
}

test('telefon masaüstü adresine gelince bildirim adresiyle birlikte telefon arayüzüne gider', async () => {
  const betik = await kaynak('telefon-yonlendir.js');
  const t = yonlendir({ hash: '#cards/3' });
  runInNewContext(betik, t.pencere);
  assert.equal(t.pencere.location.gidilen, '/m/#cards/3');
});

test('bilgisayar ve tablet masaüstü arayüzünde kalır', async () => {
  const betik = await kaynak('telefon-yonlendir.js');
  for (const ayar of [
    { kaba: false, en: 390 },
    { kaba: true, en: 820, boy: 1180 },
  ]) {
    const t = yonlendir(ayar);
    runInNewContext(betik, t.pencere);
    assert.equal(t.pencere.location.gidilen, undefined);
    assert.equal(t.olaylar.DOMContentLoaded, undefined);
  }
});

test('masaüstü görünümünü seçen telefon kalır ve telefon görünümüne dönüş düğmesi alır', async () => {
  const betik = await kaynak('telefon-yonlendir.js');
  const t = yonlendir({ secim: 'masaustu', hash: '#home' });
  runInNewContext(betik, t.pencere);
  assert.equal(t.pencere.location.gidilen, undefined);
  t.olaylar.DOMContentLoaded();
  assert.equal(t.eklenen.length, 2);
  assert.equal(t.eklenen[0].textContent, 'Telefon görünümü');
  t.eklenen[0].tik();
  assert.equal(t.depo.has('kasa.gorunum'), false);
  assert.equal(t.pencere.location.href, '/m/#home');
});

test('tarayıcı seçimi saklayamıyorsa adresteki işaret telefonu masaüstünde tutar', async () => {
  const betik = await kaynak('telefon-yonlendir.js');
  const t = yonlendir({ search: '?gorunum=masaustu', hash: '#home' });
  runInNewContext(betik, t.pencere);
  assert.equal(t.pencere.location.gidilen, undefined);
  const baska = yonlendir({ search: '?gorunum=masaustux' });
  runInNewContext(betik, baska.pencere);
  assert.equal(baska.pencere.location.gidilen, '/m/');
});

test('masaüstü sayfası yönlendirme betiğini modülden önce, klasik betik olarak yükler', async () => {
  const html = await kaynak('index.html');
  const yon = html.indexOf('<script src="/telefon-yonlendir.js');
  assert.ok(yon > 0);
  assert.ok(yon < html.indexOf('<script type="module"'));
});

test('hızlı giderde yalnız yeni takipteki açık kartlar seçilir (takipsiz ya da kapalı karta sunucu gider almaz)', () => {
  const kartlar = [
    { id: 1, ad: 'Takipte', yeniTakip: true, aktif: true },
    { id: 2, ad: 'Eski model', yeniTakip: false, aktif: true },
    { id: 3, ad: 'Kapalı', yeniTakip: true, aktif: false },
  ];
  assert.deepEqual(
    m.giderKartlari(kartlar).map(k => k.id),
    [1]
  );
  assert.deepEqual(m.giderKartlari(undefined), []);
});

async function hizliGiderKimligi(storage, ids) {
  const app = await kaynak('m/app.js');
  const bas = app.indexOf('// ---------- hızlı gider istek kimliği ----------');
  const son = app.indexOf('// ---------- hızlı gider istek kimliği sonu ----------');
  assert.ok(bas >= 0 && son > bas);
  const baglam = {
    sessionStorage: storage,
    crypto: { randomUUID: () => ids.shift() },
  };
  runInNewContext(app.slice(bas, son) + '\nthis.kimlik = { al: giderIstekId, temizle: giderIstekTemizle };', baglam);
  return baglam.kimlik;
}

test('hızlı gider yanıtı belirsiz kalınca aynı sekmede ve yeniden yüklemede istek kimliği korunur', async () => {
  const depo = new Map();
  const storage = {
    getItem: key => depo.get(key) ?? null,
    setItem: (key, value) => depo.set(key, value),
    removeItem: key => depo.delete(key),
  };
  const ilkId = '11111111-1111-4111-8111-111111111111';
  const yeniId = '22222222-2222-4222-8222-222222222222';
  const ilk = await hizliGiderKimligi(storage, [ilkId]);
  assert.equal(ilk.al(), ilkId);
  assert.equal(ilk.al(), ilkId, 'Aynı formda değişen gider de ilk istek kimliğini taşır.');
  const yeniden = await hizliGiderKimligi(storage, [yeniId]);
  assert.equal(yeniden.al(), ilkId, 'Aynı sekmede sayfa yeniden yüklense de yanıtı belirsiz istek yinelenir.');
  yeniden.temizle(ilkId);
  assert.equal(depo.size, 0, 'Başarı kesinleşince bekleyen kimlik silinir.');
  assert.equal(yeniden.al(), yeniId, 'Sonraki gider yeni bir kimlik alır.');
});

test('hızlı giderde başka isteğin temizlenmesi bekleyen kimliği kaldırmaz ve depolama kapalıysa bellek kullanılır', async () => {
  const ilkId = '33333333-3333-4333-8333-333333333333';
  const yeniId = '44444444-4444-4444-8444-444444444444';
  const storage = {
    getItem: () => {
      throw new Error('disabled');
    },
    setItem: () => {
      throw new Error('disabled');
    },
    removeItem: () => {
      throw new Error('disabled');
    },
  };
  const kimlik = await hizliGiderKimligi(storage, [ilkId, yeniId]);
  assert.equal(kimlik.al(), ilkId);
  kimlik.temizle(yeniId);
  assert.equal(kimlik.al(), ilkId);
  kimlik.temizle(ilkId);
  assert.equal(kimlik.al(), yeniId);
});

test('mobil benzer kayıt sorgusu sürerken gider değişirse eski tutar kaydedilmez', async () => {
  const kaynakKod = await kaynak('m/app.js');
  const bas = kaynakKod.indexOf('async function hizliIslemAc()');
  const son = kaynakKod.indexOf('function kurtarmaAc()', bas);
  assert.ok(bas >= 0 && son > bas);
  const h = (tag, props = {}, ...items) => {
    const node = {
      tag,
      props,
      children: items.flat(Infinity).filter(x => x != null),
      listeners: {},
      value: props.value ?? '',
      hidden: props.hidden ?? false,
      disabled: false,
      textContent: items
        .flat(Infinity)
        .filter(x => typeof x === 'string')
        .join(''),
      addEventListener(name, fn) {
        this.listeners[name] = fn;
      },
      replaceChildren(...children) {
        this.children = children.flat(Infinity);
      },
      focus() {},
      find(predicate) {
        return predicate(this)
          ? this
          : this.children
              .filter(x => x && typeof x === 'object')
              .map(x => x.find(predicate))
              .find(Boolean);
      },
      querySelector(selector) {
        return this.find(x => x.tag === selector);
      },
    };
    for (const [key, fn] of Object.entries(props))
      if (key.startsWith('on') && typeof fn === 'function') node.listeners[key.slice(2).toLowerCase()] = fn;
    return node;
  };
  let root,
    finishLookup,
    writes = 0;
  const context = {
    h,
    acikSayfa: null,
    editorMu: () => true,
    ORTAK: 'Ortak',
    durum: { islemOnbellek: [{ cari: 'Eski', tarih: '2026-09-23' }] },
    api: (path, options) => {
      if (path === '/api/kanallar') return [{ ad: 'MEZAT', aktif: true }];
      if (path === '/api/kredikartlari') return [];
      if (path === '/api/islemler/benzerlik')
        return new Promise(resolve => {
          finishLookup = resolve;
        });
      if (path === '/api/islemler' && options.method === 'POST') writes++;
      return {};
    },
    isoGun: () => '2026-09-23',
    gunEkle: date => date,
    kisaTarih: date => date,
    kanalRengi: () => ({ z: '#fff', r: '#000' }),
    giderKartlari: () => [],
    GIDER_TURLERI: ui.GIDER_TURLERI,
    TURSUZ_AD: ui.TURSUZ_AD,
    tipAdi: type => type,
    tutarCoz: value => Number(value) * 100,
    tl: value => String(value),
    giderIstekId: () => '11111111-1111-4111-8111-111111111111',
    giderIstekTemizle: () => {},
  };
  context.sayfaAc = factory => {
    const kapat = () => {
      context.acikSayfa = null;
    };
    context.acikSayfa = { kapat };
    root = factory(kapat);
  };
  runInNewContext(kaynakKod.slice(bas, son) + '\nthis.hizliIslemAcTest = hizliIslemAc;', context);
  await context.hizliIslemAcTest();
  const amount = root.find(n => n.tag === 'input' && n.props['aria-label'] === 'Tutar');
  amount.value = '75';
  amount.listeners.input();
  const cari = root.find(n => n.tag === 'input' && n.props.placeholder === 'Firma, kişi ya da ödeme yeri');
  cari.value = 'Kargo';
  cari.listeners.input();
  root.find(n => n.tag === 'button' && n.textContent === 'MEZAT').listeners.click();
  const saving = root.find(n => n.tag === 'button' && n.textContent === 'Kaydet' && n.props.class === 'dugme ana').listeners.click();
  assert.equal(typeof finishLookup, 'function');
  amount.value = '80';
  amount.listeners.input();
  finishLookup([]);
  await saving;
  assert.equal(writes, 0);
  assert.match(root.find(n => n.props.role === 'alert').textContent, /Alanlar benzer kayıt kontrolü sırasında değişti/);
});

test('mobil hızlı gider kapatılmışken POST sonucu görünür kalır ve istek kimliği yalnız başarıda temizlenir', async () => {
  const kaynakKod = await kaynak('m/app.js');
  const bas = kaynakKod.indexOf('async function hizliIslemAc()');
  const son = kaynakKod.indexOf('function kurtarmaAc()', bas);
  assert.ok(bas >= 0 && son > bas);
  const h = (tag, props = {}, ...items) => {
    const node = {
      tag,
      props,
      children: items.flat(Infinity).filter(x => x != null),
      listeners: {},
      value: props.value ?? '',
      hidden: props.hidden ?? false,
      disabled: false,
      textContent: items
        .flat(Infinity)
        .filter(x => typeof x === 'string')
        .join(''),
      addEventListener(name, fn) {
        this.listeners[name] = fn;
      },
      replaceChildren(...children) {
        this.children = children.flat(Infinity);
      },
      focus() {},
      find(predicate) {
        return predicate(this)
          ? this
          : this.children
              .filter(x => x && typeof x === 'object')
              .map(x => x.find(predicate))
              .find(Boolean);
      },
      querySelector(selector) {
        return this.find(x => x.tag === selector);
      },
    };
    for (const [key, fn] of Object.entries(props))
      if (key.startsWith('on') && typeof fn === 'function') node.listeners[key.slice(2).toLowerCase()] = fn;
    return node;
  };
  let root, post;
  let temizleme = 0,
    yenileme = 0;
  const bildirimler = [];
  const istekler = [];
  const context = {
    h,
    acikSayfa: null,
    editorMu: () => true,
    ORTAK: 'Ortak',
    durum: { islemOnbellek: [{ cari: 'Eski', tarih: '2026-09-23' }] },
    api: (path, options) => {
      if (path === '/api/kanallar') return [{ ad: 'MEZAT', aktif: true }];
      if (path === '/api/kredikartlari' || path === '/api/islemler/benzerlik') return [];
      if (path === '/api/islemler' && options.method === 'POST') {
        istekler.push(options.body);
        return new Promise((resolve, reject) => {
          post = { resolve, reject };
        });
      }
      throw new Error(`Beklenmeyen istek: ${path}`);
    },
    isoGun: () => '2026-09-23',
    gunEkle: date => date,
    kisaTarih: date => date,
    kanalRengi: () => ({ z: '#fff', r: '#000' }),
    giderKartlari: () => [],
    GIDER_TURLERI: ui.GIDER_TURLERI,
    TURSUZ_AD: ui.TURSUZ_AD,
    tipAdi: type => type,
    tutarCoz: value => Number(value) * 100,
    tl: value => String(value),
    giderIstekId: () => '11111111-1111-4111-8111-111111111111',
    giderIstekTemizle: () => {
      temizleme++;
    },
    tost: (mesaj, hata) => bildirimler.push({ mesaj, hata: Boolean(hata) }),
    ciz: () => {
      yenileme++;
    },
  };
  context.sayfaAc = (factory, _title) => {
    const kapat = () => {
      if (context.acikSayfa?.kapat !== kapat) return;
      context.acikSayfa.kapanirken?.();
      context.acikSayfa = null;
    };
    context.acikSayfa = { kapat };
    root = factory(kapat);
  };
  runInNewContext(kaynakKod.slice(bas, son) + '\nthis.hizliIslemAcTest = hizliIslemAc;', context);

  const gonder = async () => {
    await context.hizliIslemAcTest();
    const tutar = root.find(n => n.tag === 'input' && n.props['aria-label'] === 'Tutar');
    tutar.value = '75';
    tutar.listeners.input();
    const cari = root.find(n => n.tag === 'input' && n.props.placeholder === 'Firma, kişi ya da ödeme yeri');
    cari.value = 'Kargo';
    cari.listeners.input();
    root.find(n => n.tag === 'button' && n.textContent === 'MEZAT').listeners.click();
    const sonuc = root.find(n => n.tag === 'button' && n.textContent === 'Kaydet' && n.props.class === 'dugme ana').listeners.click();
    await new Promise(resolve => setImmediate(resolve));
    assert.ok(post, 'POST isteği başladı');
    context.acikSayfa.kapat();
    assert.match(bildirimler.at(-1).mesaj, /Gider kaydı sürüyor/);
    return { sonuc };
  };

  const { sonuc: ilk } = await gonder();
  post.reject(new Error('Bağlantı kesildi'));
  await ilk;
  assert.match(bildirimler.at(-1).mesaj, /sonucu doğrulanamadı.*İşlemlerden kontrol edin/);
  assert.equal(bildirimler.at(-1).hata, true);
  assert.equal(temizleme, 0, 'Yanıtı alınamayan isteğin kimliği korunur');
  assert.equal(yenileme, 0);

  post = null;
  const { sonuc: ikinci } = await gonder();
  assert.equal(istekler[1].istekId, istekler[0].istekId, 'Tekrar aynı istek kimliğini kullanır');
  post.resolve({});
  await ikinci;
  assert.match(bildirimler.at(-1).mesaj, /İşlem eklendi/);
  assert.equal(temizleme, 1, 'Kimlik yalnız kesin başarıda temizlenir');
  assert.equal(yenileme, 1);
});

test('mobil alt sayfa kapanışı formun kayıt durumu bildirimini tek kez çalıştırır', async () => {
  const kaynakKod = await kaynak('m/app.js');
  const bas = kaynakKod.indexOf('function sayfaAc(');
  const son = kaynakKod.indexOf('async function hizliIslemAc()', bas);
  assert.ok(bas >= 0 && son > bas);
  let kapanislar = 0;
  const context = {
    acikSayfa: null,
    sayfaKapatAnlik: () => {},
    $: () => ({ replaceChildren() {} }),
    document: { activeElement: null, addEventListener() {}, removeEventListener() {} },
    history: {
      state: null,
      pushState(state) {
        this.state = state;
      },
      back() {
        this.state = null;
      },
    },
    kok: { inert: false },
    h: () => ({ querySelector: () => null }),
    setTimeout: () => 0,
  };
  runInNewContext(kaynakKod.slice(bas, son) + '\nthis.sayfaAcTest = sayfaAc;', context);
  context.sayfaAcTest(() => null, 'Hızlı işlem');
  const acilan = context.acikSayfa;
  acilan.kapanirken = () => {
    kapanislar++;
  };
  acilan.kapat();
  acilan.kapat();
  assert.equal(kapanislar, 1);
  assert.equal(context.acikSayfa, null);
  assert.equal(context.kok.inert, false);
});

// --- Gider türü (telefon arayüzü): sınıflandırmadır; liste tek kaynaktan (ui-core GIDER_TURLERI) gelir ---
const sahteH = (tag, props = {}, ...items) => {
  const node = {
    tag,
    props,
    children: items.flat(Infinity).filter(x => x != null && x !== false),
    listeners: {},
    value: props.value ?? '',
    hidden: props.hidden ?? false,
    metin: items
      .flat(Infinity)
      .filter(x => typeof x === 'string')
      .join(''),
    get textContent() {
      return (
        this.metin +
        this.children
          .filter(x => typeof x === 'object')
          .map(x => x.textContent)
          .join('')
      );
    },
    // Gerçek DOM gibi: replaceChildren diziyi düzleştirmez, null/false atlamaz; düğüm olmayan her değer metne döner
    // ("null", "[object HTMLDivElement]"). Düzleştirme yalnız h()'nin işidir.
    replaceChildren(...children) {
      const dugumler = children.map(x => (typeof x === 'string' || (x && typeof x === 'object' && !Array.isArray(x)) ? x : String(x)));
      this.children = dugumler.filter(x => typeof x === 'object');
      this.metin = dugumler.filter(x => typeof x === 'string').join('');
    },
    addEventListener(name, fn) {
      this.listeners[name] = fn;
    },
    focus() {},
    find(predicate) {
      return predicate(this)
        ? this
        : this.children
            .filter(x => x && typeof x === 'object')
            .map(x => x.find(predicate))
            .find(Boolean);
    },
    querySelector(selector) {
      return this.find(x => x.tag === selector);
    },
  };
  for (const [key, fn] of Object.entries(props))
    if (key.startsWith('on') && typeof fn === 'function') node.listeners[key.slice(2).toLowerCase()] = fn;
  return node;
};

test('mobil işlem listesi ve ayrıntısı gider türünün adını gösterir; türsüz kayıt "Türü belirlenmemiş" yazar', async () => {
  const kayitlar = [
    { ...islemSatiri(3, '2026-09-21', 'Kargo'), giderTuru: 'KargoNakliye' },
    { ...islemSatiri(2, '2026-09-20', 'Kira'), giderTuru: null },
    { ...islemSatiri(1, '2026-09-19', 'Kart'), giderTuru: 'KartOdemesi' },
  ];
  const { context, ekran } = await mobilIslemEkranlari(yol => {
    if (yol === '/api/kanallar') return [{ ad: 'MEZAT' }];
    if (yol === '/api/islemler/3') return kayitlar[0];
    return { kayitlar, sonrakiImlec: null, devamVar: false };
  });
  const liste = await context.EKRANLAR.islemler(ekran, () => true);
  const metin = liste.textContent;
  assert.match(metin, /Kargo.*Kargo ve nakliye/);
  assert.match(metin, /Kira.*Türü belirlenmemiş/);
  assert.match(metin, /Kart.*Kredi kartı ödemesi/);
  const ayrinti = await context.EKRANLAR.islem({ id: 3 }, () => true);
  assert.match(ayrinti.textContent, /Gider türüKargo ve nakliye/);
});

test('mobil aylık gider türleri: tür başına kutu, sıfırdan farklı kanal tutarları, POS özeti ve uyarı; gider eksi', async () => {
  const kaynakKod = await kaynak('m/app.js');
  const bas = kaynakKod.indexOf('async function giderTuruYukle(');
  const son = kaynakKod.indexOf('function ayKaydir(', bas);
  assert.ok(bas >= 0 && son > bas);
  const istekler = [];
  const context = {
    h: sahteH,
    api: async yol => {
      istekler.push(yol);
      return {
        yil: 2026,
        ay: 9,
        satirlar: [
          {
            tur: 'PosKomisyonu',
            ad: 'POS komisyonu (BSMV dahil)',
            kanallar: [
              { kanal: 'MEZAT', tutar: 300 },
              { kanal: 'TOPTAN', tutar: 0 },
            ],
            ortak: 0,
            genel: 50,
            dagilimBekleyen: 0,
            toplam: 350,
          },
        ],
        pos: { toplam: { brutKartSatisi: 18918.92, posKomisyonu: 350, oran: 0.0185 }, web: {}, magaza: {} },
        uyari: 'Kilitli ayda tür toplamları dondurulmuş rapordan farklı olabilir.',
      };
    },
    imzali: tutar => `${tutar > 0 ? '+' : ''}${tutar} ₺`,
    isaretSinifi: tutar => (tutar < 0 ? 'eksi' : ''),
    giderTuruAdi: ui.giderTuruAdi,
    giderTuruPosMetni: ui.giderTuruPosMetni,
  };
  runInNewContext(kaynakKod.slice(bas, son) + '\nthis.yukle = giderTuruYukle;', context);
  const kutu = sahteH('div');
  await context.yukle(kutu, 2026, 9, () => true);
  assert.deepEqual(istekler, ['/api/rapor/gider-turleri?yil=2026&ay=9']);
  const metin = kutu.textContent;
  assert.match(metin, /Gider türleri/);
  assert.match(metin, /POS komisyonu \(BSMV dahil\)-350 ₺/);
  assert.match(metin, /MEZAT-300 ₺/);
  assert.doesNotMatch(metin, /TOPTAN/, 'sıfır kanal tutarı yazılmaz');
  assert.match(metin, /Genel kasa-50 ₺/);
  assert.match(metin, /POS komisyonu: 350,00 ₺, kart satışının %1,85'si/);
  assert.match(metin, /Kilitli ayda tür toplamları/);
  assert.doesNotMatch(metin, /null|undefined|\[object/, 'Dizi ya da boş değer metin olarak yazılmaz');
  // Uyarı ve POS özeti yokken de boş değerler "null" diye yazılmaz.
  context.api = async () => ({ yil: 2026, ay: 9, satirlar: [], pos: null, uyari: null });
  const bos = sahteH('div');
  await context.yukle(bos, 2026, 9, () => true);
  assert.match(bos.textContent, /Bu ay için gider yok\./);
  assert.doesNotMatch(bos.textContent, /null|undefined|\[object/);
});

test('mobil aylık gider türleri alınamazsa yalnız kendi hata satırını yazar ve geç kalan yanıt eski ekrana yazmaz', async () => {
  const kaynakKod = await kaynak('m/app.js');
  const bas = kaynakKod.indexOf('async function giderTuruYukle(');
  const son = kaynakKod.indexOf('function ayKaydir(', bas);
  const context = {
    h: sahteH,
    api: async () => {
      throw new Error('Sunucuya ulaşılamadı.');
    },
    imzali: String,
    isaretSinifi: () => '',
    giderTuruAdi: ui.giderTuruAdi,
    giderTuruPosMetni: ui.giderTuruPosMetni,
  };
  runInNewContext(kaynakKod.slice(bas, son) + '\nthis.yukle = giderTuruYukle;', context);
  const kutu = sahteH('div');
  await context.yukle(kutu, 2026, 9, () => true);
  assert.match(kutu.find(n => n.props.role === 'alert').textContent, /Gider türleri alınamadı: Sunucuya ulaşılamadı\./);
  const eski = sahteH('div');
  await context.yukle(eski, 2026, 9, () => false);
  assert.equal(eski.children.length, 0);
  // Aylık ekran bölümü beklemez ve hatasını yutmaz: yüklemenin sonucu rapor çizimini geciktirmez.
  assert.match(kaynakKod, /\n {2}giderTuruYukle\(turKutusu, yil, ayNo, guncelMi\);/);
});

test('mobil hızlı gider türü seçeneklerini tek listeden kurar ve her yazmada açıkça gönderir ("" = türsüz)', async () => {
  const kaynakKod = await kaynak('m/app.js');
  const bas = kaynakKod.indexOf('async function hizliIslemAc()');
  const son = kaynakKod.indexOf('function kurtarmaAc()', bas);
  const yazilanlar = [];
  let root;
  const context = {
    h: sahteH,
    acikSayfa: null,
    editorMu: () => true,
    ORTAK: 'Ortak',
    durum: { islemOnbellek: [{ cari: 'Eski', tarih: '2026-09-23' }] },
    api: (path, options) => {
      if (path === '/api/kanallar') return [{ ad: 'MEZAT', aktif: true }];
      if (path === '/api/kredikartlari') return [];
      if (path === '/api/islemler/benzerlik') return [];
      if (path === '/api/islemler' && options.method === 'POST') yazilanlar.push(options.body);
      return {};
    },
    isoGun: () => '2026-09-23',
    gunEkle: date => date,
    kisaTarih: date => date,
    kanalRengi: () => ({ z: '#fff', r: '#000' }),
    giderKartlari: () => [],
    GIDER_TURLERI: ui.GIDER_TURLERI,
    TURSUZ_AD: ui.TURSUZ_AD,
    tipAdi: tip => tip,
    tutarCoz: value => Number(value) * 100,
    tl: String,
    giderIstekId: () => '11111111-1111-4111-8111-111111111111',
    giderIstekTemizle: () => {},
    tost: () => {},
    ciz: () => {},
    islemleriYukle: async () => ({}),
    ayKaydir: ay => ay,
  };
  context.sayfaAc = factory => {
    const kapat = () => {
      context.acikSayfa = null;
    };
    context.acikSayfa = { kapat };
    root = factory(kapat);
  };
  runInNewContext(kaynakKod.slice(bas, son) + '\nthis.ac = hizliIslemAc;', context);
  const doldur = async tur => {
    await context.ac();
    const tutar = root.find(n => n.tag === 'input' && n.props['aria-label'] === 'Tutar');
    tutar.value = '75';
    tutar.listeners.input();
    const cari = root.find(n => n.tag === 'input' && n.props.placeholder === 'Firma, kişi ya da ödeme yeri');
    cari.value = 'Kargo';
    cari.listeners.input();
    root.find(n => n.tag === 'button' && n.textContent === 'MEZAT').listeners.click();
    const secim = root.find(n => n.tag === 'select' && n.props['aria-label'] === 'Gider türü');
    assert.ok(secim, 'Gider türü seçimi var');
    assert.deepEqual(
      secim.children.map(o => [o.props.value, o.textContent]),
      [['', 'Türü belirlenmemiş'], ...Object.entries(ui.GIDER_TURLERI)]
    );
    if (tur) secim.listeners.change({ target: { value: tur } });
    await root.find(n => n.tag === 'button' && n.textContent === 'Kaydet' && n.props.class === 'dugme ana').listeners.click();
  };
  await doldur(null);
  assert.equal(yazilanlar[0].giderTuru, '', 'seçilmeyen tür "" gider');
  await doldur('Maas');
  assert.equal(yazilanlar[1].giderTuru, 'Maas');
});

// --- Haftanın ayrıntısı (telefon): docs/specs/2026-12-03-haftanin-ayrintisi.md ---
const HAFTA_BUGUN = '2026-12-03';
const haftaKalem = (ek = {}) => ({
  tarih: '2026-12-02',
  aciklama: 'Kargo ödemesi',
  kaynak: 'Gider',
  giderTuru: 'KargoNakliye',
  otomatik: false,
  gecikmis: false,
  not: null,
  kanallar: [
    { kanal: 'MEZAT', tutar: 300 },
    { kanal: 'PERAKENDE', tutar: 0 },
    { kanal: 'TOPTAN', tutar: 200 },
  ],
  kanalDisi: 50,
  toplam: 550,
  ...ek,
});
const haftaYanit = (ek = {}) => ({
  baslangic: '2026-12-01',
  bitis: '2026-12-06',
  durum: 'BuHafta',
  kanallar: ['MEZAT', 'PERAKENDE', 'TOPTAN'],
  ozet: { kanallar: [], toplamGelen: 0, toplamGiden: 550, kasaSonucu: -550, kasaDevir: 9450 },
  odenenler: [haftaKalem()],
  odenecekler: [
    haftaKalem({
      tarih: '2026-11-20',
      aciklama: 'Ahmet Yılmaz çeki',
      kaynak: 'Cek',
      giderTuru: null,
      gecikmis: true,
      kanallar: [{ kanal: 'MEZAT', tutar: 1000 }],
      kanalDisi: 0,
      toplam: 1000,
    }),
    haftaKalem({
      tarih: '2026-12-05',
      aciklama: 'Banka kartı',
      kaynak: 'KartOdemesi',
      giderTuru: null,
      not: 'Ekstre henüz kesilmedi, tutar artabilir.',
      kanallar: [],
      kanalDisi: 700,
      toplam: 700,
    }),
  ],
  toplamlar: {
    odenen: [
      { kanal: 'MEZAT', tutar: 300 },
      { kanal: 'TOPTAN', tutar: 200 },
    ],
    odenenKanalDisi: 50,
    odenecek: [{ kanal: 'MEZAT', tutar: 1000 }],
    odenecekKanalDisi: 700,
  },
  tahmin: {
    kanallar: [
      { kanal: 'MEZAT', tutar: 8000 },
      { kanal: 'TOPTAN', tutar: 1250 },
    ],
    kanalDisi: 700,
    genelKasa: 7750,
  },
  uyari: null,
  ...ek,
});
const haftaListe = () => [
  {
    donem: { start: '2026-11-24', end: '2026-11-30' },
    kanallar: [{ kanal: 'MEZAT', gelen: 10, giden: 5, sonuc: 5, devir: 100 }],
    toplamGelen: 10,
    toplamGiden: 5,
    kasaSonucu: 5,
    kasaDevir: 100,
    dagilimBekleyenTutar: 0,
  },
  {
    donem: { start: '2026-12-01', end: HAFTA_BUGUN },
    kanallar: [{ kanal: 'MEZAT', gelen: 0, giden: 300, sonuc: -300, devir: 8300 }],
    toplamGelen: 0,
    toplamGiden: 550,
    kasaSonucu: -550,
    kasaDevir: 9450,
    dagilimBekleyenTutar: 0,
  },
];
// m/app.js'in haftalık, dönem ve ayrıntı kodunu sahte yardımcılarla çalıştırır; istekler api(yol) çağrılarıdır.
async function haftaEkranlari(api, { rol = 'viewer' } = {}) {
  const kod = await kaynak('m/app.js');
  const bas = kod.indexOf('function haftaSatirlari(');
  const son = kod.indexOf('async function ayKilidi(', bas);
  assert.ok(bas >= 0 && son > bas);
  const gidilen = [];
  const durum = { acikHafta: -1, donemOnbellek: [], rol, islemFiltre: {} };
  const context = {
    EKRANLAR: {},
    durum,
    h: sahteH,
    api: async yol => api(yol),
    haftalar: async () => (durum.donemOnbellek = await api('/api/rapor/haftalik')),
    acikDonem: liste => ui.currentPeriod(liste, HAFTA_BUGUN),
    ikon: () => sahteH('span'),
    renkliNokta: () => sahteH('span'),
    kanalRozet: kanal => sahteH('span', {}, kanal),
    okIsareti: () => sahteH('span'),
    etiket: metin => sahteH('div', { class: 'etiket' }, metin),
    boySinifi: () => '',
    isaretSinifi: () => '',
    imzali: tutar => String(tutar),
    f2: tutar => String(tutar),
    tl: tutar => `${tutar} ₺`,
    kisaTarih: tarih => tarih,
    donemAdi: donem => `${donem.start}..${donem.end}`,
    bolunmusMu: () => false,
    haftaSatirlari: undefined,
    isoGun: () => HAFTA_BUGUN,
    gunEkle: m.gunEkle,
    giderTuruAdi: ui.giderTuruAdi,
    haftaKaynakAdi: ui.haftaKaynakAdi,
    haftaKanalSutunlari: ui.haftaKanalSutunlari,
    gelecekDonemler: ui.gelecekDonemler,
    HAFTA_ILERI_GUN: ui.HAFTA_ILERI_GUN,
    HAFTA_BU_HAFTA_NOTU: ui.HAFTA_BU_HAFTA_NOTU,
    HAFTA_ODENEN_BOS: ui.HAFTA_ODENEN_BOS,
    HAFTA_ODENECEK_BOS: ui.HAFTA_ODENECEK_BOS,
    git: (ekran, parametre) => gidilen.push([ekran, parametre]),
  };
  runInNewContext(`${kod.slice(bas, son)}\nthis.cikis = { haftalik: EKRANLAR.haftalik, donem: EKRANLAR.donem };`, context);
  return { ...context.cikis, durum, gidilen };
}
const bekle = async () => {
  for (let i = 0; i < 8; i++) await new Promise(cozum => setImmediate(cozum));
};
const haftaApi =
  (ek = {}) =>
  async yol => {
    const yanitlar = { '/api/rapor/haftalik': haftaListe(), ...ek };
    if (!(yol in yanitlar)) throw new Error(`Beklenmeyen istek: ${yol}`);
    const y = yanitlar[yol];
    if (typeof y === 'function') return y();
    if (y instanceof Error) throw y;
    return y;
  };
const temizmi = metin => assert.doesNotMatch(metin, /null|undefined|\[object/, 'Dizi ya da boş değer metin olarak yazılmaz');

test('mobil dönem ayrıntısı /api/rapor/hafta yükler; kalem başına kutuda yalnız sıfırdan farklı kanal payları, gecikmiş işaretli, bu haftada tahmin', async () => {
  const istekler = [];
  const { donem } = await haftaEkranlari(haftaApi({ '/api/rapor/hafta?tarih=2026-12-01': () => (istekler.push('hafta'), haftaYanit()) }));
  const kok = await donem({ bas: '2026-12-01' }, () => true);
  await bekle();
  assert.deepEqual(istekler, ['hafta']);
  const metin = kok.textContent;
  assert.match(metin, /Ödenenler/);
  const kutular = [];
  const topla = n => {
    if (n.props?.class === 'kart-kutu') kutular.push(n);
    n.children.filter(x => typeof x === 'object').forEach(topla);
  };
  topla(kok);
  const kargo = kutular.find(k => /Kargo ödemesi/.test(k.textContent));
  assert.ok(kargo, 'ödenen kalemin kutusu');
  assert.match(kargo.textContent, /Gider · Kargo ve nakliye/);
  assert.match(kargo.textContent, /MEZAT.*300 ₺/);
  assert.match(kargo.textContent, /TOPTAN.*200 ₺/);
  assert.match(kargo.textContent, /Kanal dışı.*50 ₺/);
  assert.doesNotMatch(kargo.textContent, /PERAKENDE/, 'sıfır kanal payı yazılmaz');
  const cek = kutular.find(k => /Ahmet Yılmaz çeki/.test(k.textContent));
  assert.match(cek.textContent, /Gecikmiş/);
  assert.ok(
    cek.find(n => /gecikmis/.test(n.props.class || '')),
    'gecikmiş etiketi'
  );
  const kart = kutular.find(k => /Banka kartı/.test(k.textContent));
  assert.match(kart.textContent, /Kart ekstresi/);
  assert.match(kart.textContent, /Ekstre henüz kesilmedi, tutar artabilir\./);
  assert.doesNotMatch(kart.textContent, /Gecikmiş/);
  assert.match(metin, /Ödenecekler/);
  assert.match(metin, /Tahmini hafta sonu/);
  assert.match(metin, /Genel kasa.*7750 ₺/);
  assert.match(metin, /Bugüne kadar girilmiş gelir ve giderle\./);
  temizmi(metin);
});

test('mobil dönem ayrıntısı uyarıyı ödenecekler listesinin üstünde gösterir ve boş metinleri yazar', async () => {
  const uyari = 'Ödenecekler eksik olabilir: kart kayıtları okunamadı.';
  const bos = haftaYanit({
    uyari,
    odenenler: [],
    odenecekler: [],
    tahmin: null,
    toplamlar: { odenen: [], odenenKanalDisi: 0, odenecek: [], odenecekKanalDisi: 0 },
  });
  const { donem } = await haftaEkranlari(haftaApi({ '/api/rapor/hafta?tarih=2026-12-01': bos }));
  const kok = await donem({ bas: '2026-12-01' }, () => true);
  await bekle();
  const metin = kok.textContent;
  assert.match(metin, /Bu hafta ödeme yok\./);
  assert.match(metin, /Bu haftaya vadesi düşen ödeme yok\./);
  assert.equal(kok.find(n => n.props.role === 'alert').textContent, uyari);
  assert.doesNotMatch(metin, /Tahmini hafta sonu/);
  temizmi(metin);
  for (const yok of [null, '', '  ']) {
    const { donem: d2 } = await haftaEkranlari(haftaApi({ '/api/rapor/hafta?tarih=2026-12-01': haftaYanit({ uyari: yok }) }));
    const k2 = await d2({ bas: '2026-12-01' }, () => true);
    await bekle();
    assert.equal(
      k2.find(n => n.props.role === 'alert'),
      undefined
    );
    temizmi(k2.textContent);
  }
});

test('mobil geçmiş haftada ödenecekler bölümü yoktur', async () => {
  const { donem } = await haftaEkranlari(
    haftaApi({
      '/api/rapor/hafta?tarih=2026-11-24': haftaYanit({
        baslangic: '2026-11-24',
        bitis: '2026-11-30',
        durum: 'Gecmis',
        odenecekler: [],
        tahmin: null,
      }),
    })
  );
  const kok = await donem({ bas: '2026-11-24' }, () => true);
  await bekle();
  assert.match(kok.textContent, /Ödenenler/);
  assert.doesNotMatch(kok.textContent, /Ödenecekler|Bu haftaya vadesi düşen/);
});

test('mobil dönem ayrıntısı alınamazsa yalnız kendi satırında hata yazar; geç kalan yanıt eski ekrana yazmaz', async () => {
  const { donem } = await haftaEkranlari(
    haftaApi({ '/api/rapor/hafta?tarih=2026-12-01': new Error('En çok 8 hafta ileriye bakılabilir.') })
  );
  const kok = await donem({ bas: '2026-12-01' }, () => true);
  await bekle();
  assert.match(kok.find(n => n.props.role === 'alert').textContent, /Haftanın ayrıntısı alınamadı: En çok 8 hafta ileriye bakılabilir\./);
  assert.match(kok.textContent, /Kasa sonucu/, 'dönem özeti yerinde');
  assert.match(kok.textContent, /İşlemleri gör/);
  temizmi(kok.textContent);
  const { donem: eski } = await haftaEkranlari(haftaApi({ '/api/rapor/hafta?tarih=2026-12-01': haftaYanit() }));
  const k2 = await eski({ bas: '2026-12-01' }, () => false);
  await bekle();
  assert.doesNotMatch(k2.textContent, /Kargo ödemesi|alınamadı/);
});

test('mobil gelecek hafta: listedeki satıra düşmez, ödenenler boş, ödenecekler dolu; sonraki haftaya sınıra kadar geçilir', async () => {
  const gelecek = haftaYanit({
    baslangic: '2026-12-07',
    bitis: '2026-12-13',
    durum: 'Gelecek',
    ozet: null,
    odenenler: [],
    odenecekler: [haftaKalem({ tarih: '2026-12-10', aciklama: 'Aralık kirası', kaynak: 'AylikGider', giderTuru: 'KiraAidat' })],
    tahmin: null,
  });
  const { donem, gidilen } = await haftaEkranlari(haftaApi({ '/api/rapor/hafta?tarih=2026-12-07': gelecek }));
  const kok = await donem({ bas: '2026-12-07' }, () => true);
  await bekle();
  const metin = kok.textContent;
  assert.match(metin, /2026-12-07\.\.2026-12-13/, 'başlık yanıttaki dönemden');
  assert.doesNotMatch(metin, /Kasa sonucu|Kasa devri/, 'bugünün haftasının rakamları gösterilmez');
  assert.match(metin, /Bu hafta ödeme yok\./);
  assert.match(metin, /Aralık kirası.*Aylık gider.*Kira ve aidat/);
  assert.doesNotMatch(metin, /Tahmini hafta sonu/);
  const sonraki = kok.find(n => n.tag === 'button' && /Sonraki hafta/.test(n.textContent));
  assert.ok(sonraki);
  sonraki.listeners.click();
  assert.equal(JSON.stringify(gidilen), JSON.stringify([['donem', { bas: '2026-12-14' }]]));
  temizmi(metin);
  // Bugünden 56 gün sonrası son sınırdır: 2027-01-25 haftasından sonrası yok.
  const son = haftaYanit({
    baslangic: '2027-01-25',
    bitis: '2027-01-31',
    durum: 'Gelecek',
    ozet: null,
    odenenler: [],
    odenecekler: [],
    tahmin: null,
  });
  const { donem: d2 } = await haftaEkranlari(haftaApi({ '/api/rapor/hafta?tarih=2027-01-25': son }));
  const k2 = await d2({ bas: '2027-01-25' }, () => true);
  await bekle();
  assert.equal(
    k2.find(n => n.tag === 'button' && /Sonraki hafta/.test(n.textContent)),
    undefined
  );
});

test('mobil haftalık listesi gelecek haftaları sunar; dokunmak o haftanın dönem ayrıntısına gider', async () => {
  const { haftalik, gidilen } = await haftaEkranlari(haftaApi());
  const kok = await haftalik();
  const metin = kok.textContent;
  assert.match(metin, /Gelecek haftalar/);
  const sira = kok.children.filter(x => typeof x === 'object');
  const etiketSirasi = sira.findIndex(x => x.props.class === 'etiket');
  const haftaSirasi = sira.findIndex(x => x.props.class === 'hafta');
  assert.ok(haftaSirasi >= 0 && etiketSirasi > haftaSirasi, 'Gelecek haftalar geçmiş haftaların altında');
  const dugmeler = [];
  const topla = n => {
    if (n.tag === 'button' && n.props.class === 'satir') dugmeler.push(n);
    n.children.filter(x => typeof x === 'object').forEach(topla);
  };
  topla(kok);
  assert.equal(dugmeler.length, 9, 'sekiz pazartesi haftası ve ay sonunda kesilen ikinci parça');
  assert.deepEqual(dugmeler.map(d => d.textContent).slice(0, 2), ['2026-12-07..2026-12-13', '2026-12-14..2026-12-20']);
  dugmeler[0].listeners.click();
  assert.equal(JSON.stringify(gidilen), JSON.stringify([['donem', { bas: '2026-12-07' }]]));
  temizmi(metin);
});

test('mobil haftanın ayrıntısında izleyici için yazma eylemi yoktur', async () => {
  const { donem } = await haftaEkranlari(haftaApi({ '/api/rapor/hafta?tarih=2026-12-01': haftaYanit() }), { rol: 'viewer' });
  const kok = await donem({ bas: '2026-12-01' }, () => true);
  await bekle();
  const dugmeler = [];
  const topla = n => {
    if (n.tag === 'button' || n.tag === 'input' || n.tag === 'form') dugmeler.push(n.textContent);
    n.children.filter(x => typeof x === 'object').forEach(topla);
  };
  topla(kok);
  assert.match(kok.textContent, /Ödenenler.*Ödenecekler/, 'izleyici ayrıntıyı görür');
  assert.deepEqual(
    dugmeler.filter(t => !/^(İşlemleri gör|Sonraki hafta)/.test(t)),
    []
  );
});

test('mobil dönem özeti ayrıntıdaki bugüne kadarki özetten çizilir ve not görünür; geçmiş haftada not yoktur', async () => {
  const ozet = {
    kanallar: [{ kanal: 'MEZAT', gelen: 0, giden: 300, sonuc: -300, devir: 8700 }],
    toplamGelen: 0,
    toplamGiden: 300,
    kasaSonucu: -300,
    kasaDevir: 9700,
  };
  const yol = '/api/rapor/hafta?tarih=2026-12-01';
  // Haftalık satır giden 550 der (ileri tarihli gider dahil); ayrıntının özeti 300.
  const { donem } = await haftaEkranlari(haftaApi({ [yol]: haftaYanit({ ozet }) }));
  const kok = await donem({ bas: '2026-12-01' }, () => true);
  assert.match(kok.textContent, /Toplam giden550 ₺/, 'yüklenene kadar haftalık satır');
  await bekle();
  const metin = kok.textContent;
  assert.match(metin, /Toplam giden300 ₺/);
  assert.doesNotMatch(metin, /Toplam giden550/);
  assert.match(metin, /Kasa devri9700 ₺/);
  assert.match(metin, /Giden300 ₺.*Kanal devri8700 ₺/);
  assert.equal((metin.match(/Bugüne kadar girilmiş gelir ve giderle\./g) || []).length, 2);
  temizmi(metin);
  // Ayrıntı alınamazsa satır olduğu gibi kalır, not yok.
  const { donem: d2 } = await haftaEkranlari(haftaApi({ [yol]: new Error('kesildi') }));
  const k2 = await d2({ bas: '2026-12-01' }, () => true);
  await bekle();
  assert.match(k2.textContent, /Toplam giden550 ₺/);
  assert.doesNotMatch(k2.textContent, /Bugüne kadar girilmiş/);
  // Geçmiş hafta: özet ayrıntıdan, not yok.
  const { donem: d3 } = await haftaEkranlari(haftaApi({ [yol]: haftaYanit({ durum: 'Gecmis', ozet, tahmin: null, odenecekler: [] }) }));
  const k3 = await d3({ bas: '2026-12-01' }, () => true);
  await bekle();
  assert.match(k3.textContent, /Toplam giden300 ₺/);
  assert.doesNotMatch(k3.textContent, /Bugüne kadar girilmiş/);
});

test('mobil dönem başlığı ayrıntı yüklenince sunucunun dönemini gösterir (haftalık satır ileri tarihli kayıtla kısalmış ya da uzamış olabilir)', async () => {
  const yol = '/api/rapor/hafta?tarih=2026-12-01';
  const { donem } = await haftaEkranlari(haftaApi({ [yol]: haftaYanit() }));
  const kok = await donem({ bas: '2026-12-01' }, () => true);
  // Yüklenene kadar haftalık satırın dönemi (1–3 Aralık), sonra sunucunun haftası (1–6 Aralık); iki dönem aynı anda görünmez.
  assert.match(kok.textContent, /2026-12-01\.\.2026-12-03/);
  await bekle();
  assert.match(kok.textContent, /2026-12-01\.\.2026-12-06/);
  assert.doesNotMatch(kok.textContent, /2026-12-01\.\.2026-12-03/);
  // Ayrıntı alınamazsa satırın dönemi kalır.
  const { donem: d2 } = await haftaEkranlari(haftaApi({ [yol]: new Error('kesildi') }));
  const k2 = await d2({ bas: '2026-12-01' }, () => true);
  await bekle();
  assert.match(k2.textContent, /2026-12-01\.\.2026-12-03/);
});

test('mobil raporda satırı olan gelecek haftada ayrıntı yüklenince satır rakamları özet olarak kalmaz', async () => {
  const liste = [
    ...haftaListe(),
    {
      donem: { start: '2026-12-07', end: '2026-12-13' },
      kanallar: [{ kanal: 'MEZAT', gelen: 0, giden: 900, sonuc: -900, devir: 7400 }],
      toplamGelen: 0,
      toplamGiden: 900,
      kasaSonucu: -900,
      kasaDevir: 8550,
      dagilimBekleyenTutar: 0,
    },
  ];
  const yol = '/api/rapor/hafta?tarih=2026-12-07';
  const gelecek = haftaYanit({
    baslangic: '2026-12-07',
    bitis: '2026-12-13',
    durum: 'Gelecek',
    ozet: null,
    odenenler: [],
    odenecekler: [
      haftaKalem({ tarih: '2026-12-10', aciklama: 'Aralık kirası', kaynak: 'AylikGider', giderTuru: 'KiraAidat', toplam: 900 }),
    ],
    tahmin: null,
  });
  const { donem } = await haftaEkranlari(haftaApi({ '/api/rapor/haftalik': liste, [yol]: gelecek }));
  const kok = await donem({ bas: '2026-12-07' }, () => true);
  assert.match(kok.textContent, /Toplam giden900 ₺/, 'yüklenene kadar haftalık satır');
  await bekle();
  assert.doesNotMatch(kok.textContent, /Toplam giden|Kasa sonucu|Kasa devri/);
  assert.match(kok.textContent, /Bu hafta ödeme yok\./);
  temizmi(kok.textContent);
  const { donem: d2 } = await haftaEkranlari(haftaApi({ '/api/rapor/haftalik': liste, [yol]: new Error('kesildi') }));
  const k2 = await d2({ bas: '2026-12-07' }, () => true);
  await bekle();
  assert.match(k2.textContent, /Toplam giden900 ₺/);
});
