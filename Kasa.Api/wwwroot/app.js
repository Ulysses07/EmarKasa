import {
  money,
  dateText,
  today,
  serverCents,
  sumCents,
  viewerPasswordError,
  VIEWER_PASSWORD_SHORT_MESSAGE,
  newPasswordRepeatError,
  childValues,
  logoutAndClear,
  currentPeriod,
  monthlyTotals,
  incomeSelection,
  isAbortError,
  dataHealthWarning,
  gelecekDonemler,
  haftaKaynakAdi,
  haftaKanalSutunlari,
  HAFTA_BU_HAFTA_NOTU,
  HAFTA_ODENEN_BOS,
  HAFTA_ODENECEK_BOS,
} from './ui-core.js';
import { createFinanceUi } from './finance-ui.js';
import { createNotificationUi } from './notification-ui.js';
import { createMonthlyUi } from './monthly-ui.js';
import { createCashControlsUi } from './cash-controls-ui.js';
import { createStatementImportUi } from './statement-import-ui.js';
import {
  loadPurchases,
  renderPurchases,
  renderPurchase,
  purchaseRow,
  installmentEditor,
  paymentRow,
  paymentDialog,
  cancelPayment,
  documentDialog,
} from './purchases-ui.js';
import { notificationRoute } from './push-client.js';
import {
  $,
  h,
  button,
  input,
  field,
  select,
  giderTuruSelect,
  section,
  help,
  monthPicker,
  moneyNode,
  values,
  optionalId,
  empty,
  summary,
  table,
  signedAmountField,
} from './ui-dom.js';
import {
  state,
  runtime,
  runtimeReady,
  canEditCash,
  renderId,
  push,
  toast,
  clearSession,
  api,
  run,
  act,
  closeModal,
  setModalCleanup,
  openModal,
  formDialog,
  refreshOnConflict,
  confirmSimilar,
  requestIdentity,
  requireEditor,
  page,
  registerScreens,
  navigate,
} from './ui-shell.js';
import {
  backupDiskLines,
  restoreReport,
  incomeWebPos,
  webPosInput,
  giderTuruAdi,
  giderTuruSecilebilirMi,
  giderTuruPosMetni,
} from './ui-core.js';

let monthlyRequest = 0;
let transactionsRequest = 0;
const TRANSACTION_PAGE_SIZE = 100;
const financeUi = createFinanceUi();
const monthlyUi = createMonthlyUi();
const cashControlsUi = createCashControlsUi();
const statementImportUi = createStatementImportUi();
const notificationUi = createNotificationUi();
// Gezinmenin çizdiği ekranlar (navigate): görünüm → çizim. Alış ekranları çizimden önce alış listesini yükler; bu arada başka
// ekrana geçildiyse çizmez.
registerScreens({
  purchases: async generation => {
    await loadPurchases();
    if (generation !== renderId) return;
    renderPurchases();
  },
  purchase: async (generation, id) => {
    await loadPurchases();
    if (generation !== renderId) return;
    renderPurchase(id);
  },
  home: generation => renderHome(generation),
  weekly: generation => renderWeekly(generation),
  monthly: generation => renderMonthly(generation),
  'monthly-expenses': generation => monthlyUi.render(generation),
  imports: (generation, id) => statementImportUi.render(generation, id),
  transactions: generation => renderTransactions(generation),
  tools: generation => renderTools(generation),
  cards: (generation, id) => financeUi.renderCards(generation, id),
  loans: (generation, id) => financeUi.renderLoans(generation, id),
  notifications: generation => notificationUi.render(generation),
});

async function enter(role) {
  await runtimeReady;
  if (runtime.saltOkunur && !['editor', 'viewer'].includes(role)) throw new Error('Bu görüntüleme sürümünde alıcı girişi kullanılamıyor.');
  state.role = role;
  $('#login-screen').hidden = true;
  $('#application').hidden = false;
  const destination = !runtime.saltOkunur && typeof location !== 'undefined' ? notificationRoute(location.hash, role) : null;
  await navigate(destination?.view || (role === 'alici' ? 'purchases' : 'home'), destination?.id || null);
  if (runtime.saltOkunur) $('#version').textContent = runtime.surum ? `Kasa görüntüleme · ${runtime.surum}` : 'Kasa görüntüleme';
  else
    api('/api/surum')
      .then(version => {
        $('#version').textContent = `Sürüm ${version.surum}`;
      })
      .catch(() => {});
}
$('#login-form').addEventListener('submit', event => {
  event.preventDefault();
  const form = event.currentTarget;
  run(
    form.querySelector('button'),
    async () => {
      const result = await api('/api/auth/login', { method: 'POST', body: values(form) });
      form.reset();
      await enter(result.rol);
    },
    $('#login-error')
  );
});
$('#logout').addEventListener('click', event =>
  run(event.currentTarget, () =>
    logoutAndClear(
      async () => {
        if (canEditCash()) {
          try {
            await push.disable({ bestEffort: true });
          } catch {}
        }
        await api('/api/auth/logout', { method: 'POST' });
      },
      () => {
        clearSession();
        $('#login-form input').focus();
      }
    )
  )
);
if (typeof window !== 'undefined')
  window.addEventListener('hashchange', () => {
    if (!state.role || runtime?.saltOkunur) return;
    const target = notificationRoute(location.hash, state.role);
    if (target) run(null, () => navigate(target.view, target.id));
  });
// Yeni şifre iki kez yazılır: kurtarma kodu tek kullanımlıktır, tekrar uyuşmazsa istek gönderilmez ve kod harcanmaz.
function repeatedPassword(data) {
  const rule = newPasswordRepeatError(data.yeniSifre, data.tekrar);
  if (rule) throw Object.assign(new Error(rule), { fields: { tekrar: rule } });
}
$('#recover-open').addEventListener('click', () =>
  formDialog(
    'Editör hesabını kurtar',
    h(
      'div',
      { class: 'stack' },
      help('Daha önce oluşturduğunuz tek kullanımlık kurtarma kodunu girin. Başarılı kurtarma tüm eski oturumları kapatır.'),
      field('Kullanıcı adı', input('kullanici', '', { required: true, autocomplete: 'username', maxlength: 64 })),
      field('Kurtarma kodu', input('kod', '', { required: true, autocomplete: 'off' })),
      field(
        'Yeni şifre',
        input('yeniSifre', '', { type: 'password', required: true, minlength: 12, maxlength: 1024, autocomplete: 'new-password' }),
        help('En az 12 karakter kullanın.')
      ),
      field(
        'Yeni şifreyi tekrar girin',
        input('tekrar', '', { type: 'password', required: true, minlength: 12, maxlength: 1024, autocomplete: 'new-password' })
      )
    ),
    'Şifreyi yenile',
    async form => {
      const data = values(form);
      repeatedPassword(data);
      await api('/api/auth/kurtar', { method: 'POST', body: { kullanici: data.kullanici, kod: data.kod, yeniSifre: data.yeniSifre } });
      clearSession();
      toast('Şifreniz yenilendi. Yeni şifrenizle giriş yapın.');
    }
  )
);

async function renderTools(generation) {
  page('Ayarlar', 'Kanallar, erişim ve güvenlik');
  const results = await Promise.allSettled([
    api('/api/yedek/durum'),
    api('/api/alicilar'),
    api('/api/surum'),
    api('/api/kanallar'),
    api('/api/ayarlar'),
    api('/api/kasa-esikleri'),
    api('/api/ay-kilidi'),
  ]);
  if (generation !== renderId) return;
  const [backupResult, buyersResult, versionResult, channelsResult, settingsResult, thresholdsResult, lockResult] = results;
  // Kanal formu için ay kilidi (yalnız varsayılan ve not; kuralı sunucu uygular): okunamazsa kilit bilinmiyor sayılır.
  const lockedUntil = lockResult.status === 'fulfilled' ? lockResult.value?.kilitliSonTarih || null : null;
  const backup = backupResult.status === 'fulfilled' ? backupResult.value : null;
  const buyers = buyersResult.status === 'fulfilled' ? buyersResult.value : null;
  const version = versionResult.status === 'fulfilled' ? versionResult.value : null;
  const channels = channelsResult.status === 'fulfilled' ? channelsResult.value : null;
  const settings = settingsResult.status === 'fulfilled' ? settingsResult.value : null;
  if (channels) state.channels = channels;
  const buyersContent = buyers
    ? h(
        'div',
        {},
        buyers.length
          ? buyers.map(buyer =>
              h(
                'div',
                { class: 'buyer-row' },
                h('div', {}, h('strong', {}, buyer.ad), h('small', {}, `${buyer.kullanici} · ${buyer.aktif ? 'Aktif' : 'Pasif'}`)),
                button('Düzenle', () => buyerDialog(buyer), 'small')
              )
            )
          : h('p', { class: 'plain-note' }, 'Henüz alıcı hesabı eklenmedi.')
      )
    : h('p', { class: 'form-error' }, buyersResult.reason.message);
  // Rotasyon uyarısı: yedek alındı ama saklama süresi dolan eski yedek silinemedi (disk dolabilir); hatadan ayrı gösterilir.
  // Son geri yüklemenin raporu: açılışta yapılanlar ve editörün/operatörün yapacakları (yeni izleyici şifresi, kurtarma kodu...).
  const restoreNotice = report =>
    report &&
    h(
      'div',
      { class: 'notice', role: 'status' },
      h('p', {}, report.title),
      report.items.length
        ? h(
            'ul',
            { class: 'similar-records' },
            report.items.map(item => h('li', {}, item))
          )
        : null
    );
  const backupContent = h(
    'div',
    { class: 'stack' },
    backup
      ? h(
          'div',
          {},
          h('p', { class: 'plain-note' }, `Otomatik yedek: ${backup.otomatikEtkin ? 'Açık' : 'Kapalı'}`),
          h(
            'p',
            { class: 'plain-note' },
            `Son yedek: ${backup.sonYedek ? new Date(backup.sonYedek).toLocaleString('tr-TR') : 'Henüz oluşturulmadı'}`
          ),
          h(
            'p',
            { class: 'plain-note' },
            `Son doğrulama: ${backup.sonDogrulama ? new Date(backup.sonDogrulama).toLocaleString('tr-TR') : 'Kayıt yok'}`
          ),
          ...backupDiskLines(backup).map(line => h('p', { class: 'plain-note' }, line)),
          backup.hata && h('p', { class: 'form-error' }, backup.hata),
          backup.rotasyonUyarisi && h('p', { class: 'notice', role: 'alert' }, backup.rotasyonUyarisi),
          backup.diskUyarisi && h('p', { class: 'notice', role: 'alert' }, backup.diskUyarisi),
          backup.belgeUyarisi && h('p', { class: 'notice', role: 'alert' }, backup.belgeUyarisi),
          restoreNotice(restoreReport(backup))
        )
      : h('p', { class: 'form-error' }, backupResult.reason.message),
    act(
      'Şimdi yedek indir',
      async () => {
        const blob = await api('/api/yedek', { method: 'POST', binary: true });
        download(blob, `kasa-yedek-${today()}.zip`);
        toast('Yedek dosyası indirildi.');
        await navigate('tools');
      },
      'primary'
    ),
    help('Yedeği güvenli bir yerde saklayın. Geri yükleme, çalışan uygulama durdurularak sunucuda yapılır.')
  );
  // Sunucu güvenilmeyen kaynaktan vekil başlığı aldıysa (yanlış vekil ayarı) editöre burada gösterilir.
  const security = h(
    'div',
    { class: 'stack' },
    settings?.vekilUyarisi ? h('p', { class: 'notice danger', role: 'alert' }, settings.vekilUyarisi) : null,
    h('p', { class: 'plain-note' }, 'Şifre değişikliği eski oturumları kapatır ve mevcut kurtarma kodunu geçersiz kılar.'),
    button('Şifremi değiştir', passwordDialog),
    button('Yeni kurtarma kodu oluştur', recoveryCodeDialog),
    help('Kurtarma kodu bir kez gösterilir. Şifrenizden ayrı ve güvenli bir yerde saklayın.')
  );
  security.append(
    help(
      'Değişiklik geçmişi: kasayı değiştiren kayıtların önceki ve yeni değerleri, gerekçeleri, ay kilidi açılışları ve güvenlik olayları.'
    ),
    act('Değişiklik geçmişini aç', openHistory)
  );
  const versionContent = version
    ? h(
        'div',
        { class: 'stack' },
        h('p', { class: 'plain-note' }, `Sunucu sürümü ${version.surum} · En düşük istemci sürümü ${version.minimumIstemci}`),
        version.notlar && h('p', { class: 'plain-note' }, Array.isArray(version.notlar) ? version.notlar.join('\n') : version.notlar),
        safeExternalLink(version.indirmeAdresi, 'Windows uygulamasını indir')
      )
    : h('p', { class: 'form-error' }, versionResult.reason.message);
  const channelContent = channels
    ? h(
        'div',
        {},
        channels.map(channel =>
          h(
            'div',
            { class: 'buyer-row' },
            h(
              'div',
              {},
              h('strong', {}, channel.ad),
              h('small', {}, `${channel.aktif ? 'Aktif' : 'Pasif'} · Açılış ${money(channel.acilisDevri)}`)
            ),
            button('Düzenle', () => channelDialog(channel, lockedUntil), 'small')
          )
        )
      )
    : h('p', { class: 'form-error' }, channelsResult.reason.message);
  const opening = settings
    ? h(
        'div',
        { class: 'stack' },
        h(
          'p',
          { class: 'plain-note' },
          `Takip başlangıcı ${dateText(settings.takipBaslangic)} · Genel kasa açılışı ${money(settings.kasaAcilisDevri)}`
        ),
        button('Kasa başlangıcını düzenle', () => openingDialog(settings)),
        settings.izleyiciSifreKisa ? h('p', { class: 'notice danger' }, VIEWER_PASSWORD_SHORT_MESSAGE) : null,
        button(settings.izleyiciSifreVarMi ? 'İzleyici şifresini değiştir' : 'İzleyici şifresi belirle', viewerPasswordDialog)
      )
    : h('p', { class: 'form-error' }, settingsResult.reason.message);
  const thresholds =
    thresholdsResult.status === 'fulfilled'
      ? cashControlsUi.thresholdSettings(thresholdsResult.value)
      : section('Kanal alt bakiye uyarıları', help(thresholdsResult.reason.message));
  $('#view').replaceChildren(
    h(
      'div',
      { class: 'settings-grid' },
      section(
        'Kanallar',
        channelContent,
        button('+ Kanal ekle', () => channelDialog(null, lockedUntil), 'small')
      ),
      thresholds,
      section('Kasa başlangıcı', opening),
      section(
        'Alıcı hesapları',
        buyersContent,
        button('+ Alıcı ekle', () => buyerDialog(), 'small')
      ),
      section('Hesap güvenliği', security),
      section(
        'Bildirimler',
        h(
          'div',
          { class: 'stack' },
          help('Kart ve kredi hatırlatmalarını telefonunuza veya bu bilgisayara gönderin.'),
          act('İzin, saat ve cihaz ayarları', () => notificationUi.settings())
        )
      ),
      section(
        'Ekstre / Hareket Yükle',
        h(
          'div',
          { class: 'stack' },
          help('Kart ekstresi ve banka hesap hareketi PDF’lerinden seçtiğin satırları önizleyerek kaydet.'),
          button('PDF yükle ve incele', () => navigate('imports'))
        )
      ),
      section('Yedekleme', backupContent),
      section('Uygulama sürümü', versionContent)
    )
  );
}

// Değişiklik geçmişi modülü yalnız açılınca yüklenir (denetim-ui.js).
async function openHistory() {
  const { createDenetimUi } = await import('./denetim-ui.js');
  createDenetimUi().open();
}
function pendingNotice(value) {
  return value > 0
    ? h(
        'div',
        { class: 'notice' },
        h('strong', {}, `${money(value)} dağılım bekliyor. `),
        'Bu ödeme genel kasaya yansımıştır; alış onaylanınca ilgili kanallara dağılır. Ortak gider değildir.'
      )
    : null;
}
function cashActions() {
  return canEditCash() ? [act('+ Gelir gir', () => incomeDialog()), act('+ Gider kaydet', () => expenseDialog(), 'primary')] : [];
}
// Ana sayfa özeti tek istekte: panel, kanal eşikleri ve takip özeti sunucunun tek anlık görüntüsünden gelir; bakiye, eşik
// rozeti ve kart borcu birbiriyle çelişmez, sunucu kart hesabını bir kez yapar. Eski sunucuda uç yoksa (404) panel tek başına
// alınır, eşikler ve özet eski uçlardan ayrıca yüklenir (eski davranış); uç bir kez 404 verdiyse sayfa yenilenene kadar
// yeniden denenmez. Birleşik ucun sunucu hatası (5xx) da ana sayfayı düşürmez: kasa bakiyeleri panel ucundan gelir, eşikler ve
// özet kendi uçlarından yüklenip kendi hatalarını gösterir; uç sonraki açılışta yeniden denenir. Sunucu özeti ya da eşikleri
// hesaplayamayınca paneli onlarsız (null) da döndürebilir; eksik parça aynı yolla ayrıca yüklenir. Görüntüleme sürümü yalnız
// paneli okur.
let homeSummaryMissing = false;
async function loadHomeSummary(days) {
  if (runtime.saltOkunur) return { panel: await api('/api/rapor/panel'), kasaEsikleri: null, takipOzeti: null };
  if (!homeSummaryMissing) {
    try {
      return await api(`/api/rapor/ana-sayfa?gun=${days}`);
    } catch (error) {
      if (error.status === 404) homeSummaryMissing = true;
      else if (!(error.status >= 500)) throw error;
    }
  }
  return { panel: await api('/api/rapor/panel'), kasaEsikleri: null, takipOzeti: null };
}
// İnceleme kutusu (webui-6): ana sayfa bütün alış listesini (kalem, dağılım ve ödemeleriyle) indirmez; sunucu inceleme bekleyen
// sayısını ve en yeni birkaç alışı döndürür. Eski sunucuda uç yoksa (404; GET'i olmayan /api/alis/{id} deseni yüzünden 405)
// eski davranışla liste okunup süzülür ve uç sayfa yenilenene kadar yeniden denenmez. Başka hata ana sayfaya yansır.
let reviewSummaryMissing = false;
async function loadReviewSummary(count) {
  if (!canEditCash()) return { sayi: 0, ogeler: [] };
  if (!reviewSummaryMissing) {
    try {
      return await api(`/api/alis/inceleme-ozeti?adet=${count}`);
    } catch (error) {
      if (error.status !== 404 && error.status !== 405) throw error;
      reviewSummaryMissing = true;
    }
  }
  const review = (await api('/api/alis')).filter(p => p.durum === 'Incelemede');
  return { sayi: review.length, ogeler: review.slice(0, count) };
}
async function renderHome(generation) {
  page('Kasalar', 'Genel kasa ve kanal bakiyeleri', cashActions());
  const [home, review] = await Promise.all([loadHomeSummary(30), loadReviewSummary(4)]);
  if (generation !== renderId) return;
  const panel = home.panel;
  const paymentOverview = h('div');
  const balances = h('div', { class: 'channel-balances' });
  const unassignedDebt = h('div');
  const comparisonHistory = h('div');
  const thresholdStatus = h('div');
  // Kart borcu durumu ayrı tutulur: eşikler sonradan çizilince "yüklenemedi" iletisi "yükleniyor…"a dönmez.
  let cardDebts = null;
  let debtFailed = false;
  let thresholds = [];
  const drawBalances = debts => {
    cardDebts = debts;
    const matches = (channel, debt) =>
      debt.kanalId != null && (channel.kanalId != null ? channel.kanalId === debt.kanalId : channel.kanal === debt.kanal);
    balances.replaceChildren(
      ...panel.kanallar.map(k => {
        const debt = debts ? sumCents(debts.filter(row => matches(k, row)).map(row => row.tutar)) / 100 : undefined;
        const threshold = thresholds.find(row => (k.kanalId != null ? row.kanalId === k.kanalId : row.kanal === k.kanal));
        return h(
          'div',
          { class: `channel-balance${threshold?.etkin && threshold.esikAltinda ? ' below-threshold' : ''}` },
          h('span', { class: 'channel-name' }, k.kanal),
          moneyNode(k.bakiye, k.bakiye < 0 ? 'negative' : ''),
          threshold?.etkin &&
            threshold.esikAltinda &&
            h('span', { class: 'badge pending' }, `Alt sınırın altında · Sınır ${money(threshold.tutar)}`),
          !runtime.saltOkunur &&
            h(
              'div',
              { class: 'channel-card-debt' },
              debt == null
                ? debtFailed
                  ? 'Kart borcu yüklenemedi.'
                  : 'Kart borcu yükleniyor…'
                : h('span', {}, 'Kalan kart borcu: ', moneyNode(debt))
            )
        );
      })
    );
    const other = (debts || []).filter(row => row.tutar > 0 && !panel.kanallar.some(channel => matches(channel, row)));
    unassignedDebt.replaceChildren(
      ...childValues([
        other.length > 0 &&
          h(
            'div',
            { class: 'notice' },
            other.map(row =>
              h('div', {}, `${row.kanalId == null ? 'Kanalı belirsiz kart borcu' : `${row.kanal} kart borcu`}: ${money(row.tutar)}`)
            )
          ),
        debts && help('Kart borçları kasa bakiyesine dahil edilmez; ödeme kaydedildiğinde kasadan düşer.'),
      ])
    );
  };
  drawBalances(null);
  const showOverview = (data, days) => {
    debtFailed = false;
    drawBalances(data.kanalKartBorclari || []);
    paymentOverview.replaceChildren(financeUi.overview(data, days, selected => run(null, () => loadOverview(selected))));
  };
  const loadOverview = async days => {
    try {
      const data = await api(`/api/takip/ozet?gun=${days}`);
      if (generation === renderId) showOverview(data, days);
    } catch (error) {
      if (generation === renderId && !isAbortError(error)) {
        debtFailed = true;
        drawBalances(null);
        paymentOverview.replaceChildren(
          help(`Ödeme özeti yüklenemedi: ${error.message}`),
          button('Yeniden dene', () => run(null, () => loadOverview(days)), 'small')
        );
      }
    }
  };
  const showThresholds = rows => {
    thresholds = rows;
    drawBalances(cardDebts);
    thresholdStatus.replaceChildren();
  };
  const loadThresholds = async () => {
    try {
      const rows = await api('/api/kasa-esikleri');
      if (generation === renderId) showThresholds(rows);
    } catch (error) {
      if (generation === renderId)
        thresholdStatus.replaceChildren(
          help(`Kanal uyarıları yüklenemedi: ${error.message}`),
          button('Uyarıları yeniden yükle', () => run(null, loadThresholds), 'small')
        );
    }
  };
  const loadComparisons = async () => {
    try {
      const rows = await api('/api/kasa-kontrol');
      if (generation === renderId) comparisonHistory.replaceChildren(cashControlsUi.history(rows));
    } catch (error) {
      if (generation === renderId)
        comparisonHistory.replaceChildren(
          help(`Bakiye karşılaştırmaları yüklenemedi: ${error.message}`),
          button('Geçmişi yeniden yükle', () => run(null, loadComparisons), 'small')
        );
    }
  };
  if (!runtime.saltOkunur) {
    if (home.takipOzeti) showOverview(home.takipOzeti, 30);
    else loadOverview(30);
    if (home.kasaEsikleri) showThresholds(home.kasaEsikleri);
    else loadThresholds();
    loadComparisons();
  }
  const inbox = canEditCash()
    ? section(
        'Alışlar',
        h(
          'div',
          {},
          review.sayi
            ? h(
                'p',
                { class: 'plain-note' },
                `${review.sayi} alış inceleme bekliyor. Malları ve kanal paylarını kontrol ederek onaylayabilirsiniz.`
              )
            : h('p', { class: 'plain-note' }, 'İnceleme bekleyen alış yok.'),
          review.ogeler.map(purchaseRow)
        ),
        button('Alışları aç', () => navigate('purchases'), 'small')
      )
    : null;
  const hero = h(
    'div',
    { class: 'cash-hero' },
    h(
      'div',
      {},
      h('span', { class: 'summary-label' }, 'Genel kasa'),
      h('strong', { class: 'cash-total money', role: 'region', 'aria-label': 'Genel kasa', tabindex: '0' }, money(panel.guncelKasa))
    )
  );
  const summaryCards = h(
    'div',
    { class: 'summary-strip' },
    summary('Bu haftanın sonucu', money(panel.buHaftaSonucu)),
    summary('Bu ayın sonucu', money(panel.buAySonucu)),
    summary('Kanal sayısı', String(panel.kanallar.length))
  );
  $('#view').replaceChildren(
    ...childValues([
      hero,
      runtime.saltOkunur && help('Bu ekran canlı kasa kayıtlarını görüntüler. Bu sürümde kayıtlar değiştirilemez.'),
      summaryCards,
      pendingNotice(panel.dagilimBekleyenTutar),
      !runtime.saltOkunur && financeUi.untrackedNotice(home.takipsizKayitlar),
      section('Kanal kasaları', h('div', {}, balances, thresholdStatus, unassignedDebt)),
      !runtime.saltOkunur && comparisonHistory,
      !runtime.saltOkunur && paymentOverview,
      help(
        'Yeni kart takibinde kaydedilen kart ödemeleri kasadan düşer; kredi taksitleri kendi tarihinde otomatik işlenir. Eski kayıtlarda geçiş öncesi kasa kuralı korunur. Sabit, ortak ve dağılım bekleyen giderler nedeniyle kanal toplamı genel kasadan farklı olabilir.'
      ),
      inbox,
    ])
  );
}
// Haftanın ayrıntısı (docs/specs/2026-12-03-haftanin-ayrintisi.md): kanal sütunlu Ödenenler ve Ödenecekler tabloları. Sıfır pay "–" yazılır.
const weekAmount = value => (Number(value) === 0 ? '–' : moneyNode(value));
function weekItemTable(items, data, pending) {
  const channels = data.kanallar;
  const totals = pending ? data.toplamlar.odenecek : data.toplamlar.odenen;
  const outside = pending ? data.toplamlar.odenecekKanalDisi : data.toplamlar.odenenKanalDisi;
  const columns = tutarlar => haftaKanalSutunlari(channels, tutarlar);
  const grandTotal = (shares, other) => sumCents([...shares, other]) / 100;
  const rows = items.map(item => {
    const shares = columns(item.kanallar);
    const subtitle = [
      haftaKaynakAdi(item.kaynak, pending),
      item.giderTuru ? giderTuruAdi(item.giderTuru) : null,
      item.otomatik ? 'otomatik' : null,
    ];
    return [
      dateText(item.tarih),
      h(
        'div',
        {},
        h('span', {}, item.aciklama),
        item.gecikmis && h('span', { class: 'badge pending' }, 'Gecikmiş'),
        h('div', { class: 'help' }, subtitle.filter(Boolean).join(' · ')),
        item.not && h('div', { class: 'help' }, item.not)
      ),
      ...shares.map(weekAmount),
      weekAmount(item.kanalDisi),
      weekAmount(item.toplam),
    ];
  });
  const sums = columns(totals);
  rows.push(['', h('strong', {}, 'Toplam'), ...sums.map(weekAmount), weekAmount(outside), weekAmount(grandTotal(sums, outside))]);
  const amountColumns = channels.map((_, index) => index + 2).concat([channels.length + 2, channels.length + 3]);
  return table(
    ['Tarih', 'Açıklama', ...channels, 'Kanal dışı', 'Toplam'],
    rows,
    pending ? 'Ödenecekler tablosu' : 'Ödenenler tablosu',
    amountColumns
  );
}
function weekForecast(forecast, channels) {
  const shares = haftaKanalSutunlari(channels, forecast.kanallar);
  return section(
    'Tahmini hafta sonu',
    h(
      'div',
      {},
      table(
        ['Kanal', 'Tahmini hafta sonu'],
        [
          ...channels.map((channel, index) => [channel, moneyNode(shares[index])]),
          ['Kanal dışı', moneyNode(forecast.kanalDisi)],
          ['Genel kasa', moneyNode(forecast.genelKasa)],
        ],
        'Tahmini hafta sonu tablosu',
        [1]
      ),
      help(HAFTA_BU_HAFTA_NOTU)
    )
  );
}
// replaceChildren diziyi düzleştirmez ve null'ı "null" diye yazar: çağıran childValues ile düzleştirir.
function weekDetailSections(data) {
  const warning = data.uyari?.trim();
  return [
    section('Ödenenler', data.odenenler.length ? weekItemTable(data.odenenler, data, false) : help(HAFTA_ODENEN_BOS)),
    data.durum !== 'Gecmis' &&
      section(
        'Ödenecekler',
        h(
          'div',
          {},
          warning && h('div', { class: 'notice danger', role: 'alert' }, warning),
          data.odenecekler.length ? weekItemTable(data.odenecekler, data, true) : help(HAFTA_ODENECEK_BOS)
        )
      ),
    data.tahmin && weekForecast(data.tahmin, data.kanallar),
  ];
}
// Seçilen haftanın özeti (devir, gelen, giden, kanal tablosu). Ayrıntı yüklenince sunucunun bugüne kadar sınırlı özetiyle yeniden çizilir;
// bugünün haftasında "bugüne kadar" notu eşlik eder.
function weekSummary(row, untilToday = false) {
  return [
    h(
      'div',
      { class: 'summary-strip' },
      summary('Genel kasa devri', money(row.kasaDevir)),
      summary('Dönem gelen', money(row.toplamGelen)),
      summary('Dönem giden', money(row.toplamGiden))
    ),
    pendingNotice(row.dagilimBekleyenTutar),
    table(
      ['Kanal', 'Gelen', 'Diğer gider', 'Dönem sonucu', 'Kanal devri'],
      row.kanallar.map(k => [k.kanal, moneyNode(k.gelen), moneyNode(k.giden), moneyNode(k.sonuc), moneyNode(k.devir)]),
      'Dönemin kanal sonuçları'
    ),
    h(
      'p',
      { class: 'plan-note' },
      `Genel kasa dönem sonucu: ${money(row.kasaSonucu)}. Yeni kart takibinde kaydedilen ödemeler kasadan düşer; eski kartlarda geçiş öncesi erteleme kuralı sürer. Kredi taksitleri kendi tarihinde otomatik işlenir.`
    ),
    ,
    untilToday && help(HAFTA_BU_HAFTA_NOTU),
  ];
}
const FUTURE_WEEK_TEXT = 'Bu hafta henüz başlamadı; haftalık rapor satırı yok. Vadesi düşen ödemeler aşağıdadır.';
async function renderWeekly(generation) {
  page('Haftalık kasa', 'Dönem gelirleri, giderleri ve devirler');
  const weeks = await api('/api/rapor/haftalik');
  if (generation !== renderId) return;
  if (!weeks.length) {
    $('#view').replaceChildren(empty('Henüz kasa dönemi yok', 'Takip başlangıcını Ayarlar ekranından kontrol edin.'));
    return;
  }
  let selected = currentPeriod(weeks);
  let selectedStart = selected.donem.start;
  const details = h('div');
  const summaryHost = h('div');
  const detail = h('div');
  let detailRequest = 0;
  const periods = [...gelecekDonemler(weeks).reverse(), ...[...weeks].reverse().map(w => w.donem)];
  const period = select(
    'donem',
    periods.map(p => ({ value: p.start, label: `${dateText(p.start)} – ${dateText(p.end)}` })),
    selectedStart,
    {
      'aria-label': 'Haftalık kasa dönemi',
      onchange: () => {
        selectedStart = period.value;
        selected = weeks.find(w => w.donem.start === selectedStart) || null;
        draw();
      },
    }
  );
  // Ayrıntı haftalık tablodan bağımsız yüklenir: alınamazsa yalnız kendi bölümünde hata görünür, tablo bozulmaz.
  const loadDetail = async () => {
    const request = ++detailRequest;
    detail.replaceChildren(help('Haftanın ayrıntısı yükleniyor…'));
    let data;
    try {
      data = await api(`/api/rapor/hafta?tarih=${selectedStart}`);
    } catch (error) {
      if (isAbortError(error) || request !== detailRequest || generation !== renderId) return;
      detail.replaceChildren(h('div', { class: 'notice danger', role: 'alert' }, `Haftanın ayrıntısı alınamadı: ${error.message}`));
      return;
    }
    if (request !== detailRequest || generation !== renderId) return;
    detail.replaceChildren(...childValues(weekDetailSections(data)));
    // Seçicideki ad haftalık satırın dönemidir (ileri tarihli kayıt satırı uzatabilir): seçili haftanın adı sunucunun dönemiyle aynı olsun.
    const option = [...period.children].find(o => o.value === selectedStart);
    if (option) option.textContent = `${dateText(data.baslangic)} – ${dateText(data.bitis)}`;
    // Haftalık satır bugünle sınırlı değildir (ileri tarihli kayıt dönemi uzatır): ayrıntıdaki özet varsa özet ondan çizilir.
    // Gelecek haftada özet yoktur (ozet null); raporda ileri tarihli kayıtla uzamış satırı varsa o rakamlar da gösterilmez.
    if (selected && data.durum === 'Gelecek') summaryHost.replaceChildren(help(FUTURE_WEEK_TEXT));
    else if (selected && data.ozet)
      summaryHost.replaceChildren(...childValues(weekSummary({ ...selected, ...data.ozet }, data.durum === 'BuHafta')));
  };
  const income = canEditCash() && act('Dönem geliri gir', () => incomeDialog(selected.donem.start), 'primary');
  const draw = () => {
    if (income) income.disabled = !selected;
    details.replaceChildren(...childValues(selected ? [summaryHost] : [help(FUTURE_WEEK_TEXT)]));
    summaryHost.replaceChildren(...childValues(selected ? weekSummary(selected) : []));
    loadDetail();
  };
  // Sunucunun veri sağlığı uyarısı (ör. rapor ufkunun ötesinde tarihli kayıt) yalnız son dönemde gelir ama raporun tamamı için
  // geçerlidir: seçili dönemden bağımsız, listenin üstünde gösterilir.
  const health = dataHealthWarning(weeks);
  $('#view').replaceChildren(
    ...childValues([
      health && h('div', { class: 'notice danger', role: 'alert' }, health),
      h('div', { class: 'toolbar' }, period, income),
      details,
      detail,
    ])
  );
  draw();
}
async function renderMonthly(generation, month = today().slice(0, 7)) {
  const request = ++monthlyRequest;
  page('Aylık kasa', 'Kanal bazında aylık gelir ve giderler');
  const [year, period] = month.split('-').map(Number);
  const report = await api(`/api/rapor/aylik?yil=${year}&ay=${period}`);
  if (generation !== renderId || request !== monthlyRequest) return;
  const total = monthlyTotals(report);
  const monthInput = monthPicker('ay', month, { label: 'Rapor ayı' });
  const lock = h('div');
  const typeHost = h('div');
  // Kural 2 (K2): kredi girişi Gelen ve Ay sonucu dışında, ayrı sütunda. Kural 1 ile dondurulmuş kapalı ayda (ya da eski sunucuda)
  // takipli kredi çekimi Gelen'in ve Ay sonucunun içindedir; sütun bilgi amaçlıdır.
  const creditSeparate = (report.kuralSurumu || 1) >= 2;
  const credit = report.krediGirisi || 0;
  // Sunucu sayıları kullanıcı girdisi değildir: eksi ya da üslü kredi girişi sayfayı düşürmez (serverCents).
  const unassignedCredit = (serverCents(credit) - sumCents(report.kanallar.map(k => k.krediGirisi))) / 100;
  const resultLabel = creditSeparate ? 'Ay sonucu (kredi hariç)' : 'Ay sonucu';
  $('#view').replaceChildren(
    ...childValues([
      h(
        'div',
        { class: 'toolbar' },
        monthInput.node,
        act('Ayı göster', () => renderMonthly(generation, monthInput.value))
      ),
      !runtime.saltOkunur && lock,
      report.dondurulmus &&
        h(
          'div',
          { class: 'notice', role: 'status' },
          h('strong', {}, 'Kapatılmış ay. '),
          `Rapor, ay kapatıldığı andaki haliyle gösterilir; sonraki kural değişiklikleri bu ayı etkilemez${creditSeparate ? '' : ' (eski kural: takipli kredi çekimi Gelen ve Ay sonucu içindedir)'}. Değişiklik için ayı gerekçeyle açın.`
        ),
      report.veriSagligiUyarisi && h('div', { class: 'notice', role: 'status' }, report.veriSagligiUyarisi),
      h(
        'div',
        { class: 'summary-strip' },
        summary('Aylık gelen', money(total.incoming)),
        summary('Aylık gider', money(total.expenses)),
        summary(
          resultLabel,
          money(total.result),
          creditSeparate && credit !== 0 ? `Kredi girişi ${money(credit)} sonuca dahil değildir.` : null
        )
      ),
      pendingNotice(report.dagilimBekleyenTutar),
      table(
        ['Kanal', 'Gelen', 'Kredi girişi', 'Diğer gider', 'Sabit gider', 'Kredi kartı', 'Ortak pay', resultLabel],
        report.kanallar.map(k => [
          k.kanal,
          moneyNode(k.gelen),
          moneyNode(k.krediGirisi || 0),
          moneyNode(k.cariGiden),
          moneyNode(k.sabitGider),
          moneyNode(k.krediKarti),
          moneyNode(k.ortakPay),
          moneyNode(k.aySonucu),
        ]),
        'Aylık kanal sonuçları'
      ),
      creditSeparate &&
        credit !== 0 &&
        h(
          'p',
          { class: 'plan-note' },
          `Kredi girişi: ${money(credit)}. Genel kasaya (takipli kredide kanal kasasına da) girer; aylık gelen ve ay sonucu (faaliyet sonucu) içinde değildir.${unassignedCredit !== 0 ? ` Kanala dağıtılmayan eski kredi çekimi: ${money(unassignedCredit)}.` : ''}`
        ),
      !creditSeparate &&
        report.kanallar.some(k => k.krediGirisi) &&
        h(
          'p',
          { class: 'plan-note' },
          'Bu ayın raporu eski kuralla dondurulmuştur: "Kredi girişi" sütunundaki takipli kredi çekimi "Gelen" ve "Ay sonucu" içindedir.'
        ),
      report.genelGelir > 0 &&
        h(
          'p',
          { class: 'plan-note' },
          `Yalnız genel kasa geliri: ${money(report.genelGelir)}. Yukarıdaki aylık gelen toplamına dahildir; kanal kasalarına dağıtılmaz.`
        ),
      report.genelGider > 0 &&
        h(
          'p',
          { class: 'plan-note' },
          `Yalnız genel kasa gideri: ${money(report.genelGider)}. Yukarıdaki aylık gider toplamına dahildir; kanal kasalarına dağıtılmaz.`
        ),
      typeHost,
      h(
        'p',
        { class: 'plan-note' },
        'Yeni kart takibinde ödeme kaydı; eski kartlarda geçiş öncesi erteleme kuralı geçerlidir. Kredi taksitleri tarihinde otomatik işlenir. Ortak giderler ve dağılım bekleyen tutarlar ayrı izlenir.'
      ),
    ])
  );
  loadExpenseTypes(typeHost, year, period, () => generation === renderId && request === monthlyRequest);
  if (!runtime.saltOkunur) {
    try {
      const panel = await monthlyUi.lockPanel(
        month,
        () => (generation === renderId ? renderMonthly(generation, month) : Promise.resolve()),
        report
      );
      if (generation === renderId && request === monthlyRequest) lock.replaceChildren(panel);
    } catch (error) {
      if (generation === renderId && request === monthlyRequest) lock.replaceChildren(help(`Ay kilidi yüklenemedi: ${error.message}`));
    }
  }
}
// Aylık raporun "Gider türleri" bölümü (spec "Telefona uyumlu web arayüzü"): aylık rapordan bağımsız yüklenir, kendi hatasını gösterir ve
// aylık raporu bozmaz. Salt okunurdur; izleyici de görür. Tutarlar gider olarak eksi ve kırmızı, sağa hizalı yazılır.
async function loadExpenseTypes(host, year, month, current) {
  let report;
  try {
    report = await api(`/api/rapor/gider-turleri?yil=${year}&ay=${month}`);
  } catch (error) {
    if (isAbortError(error) || !current()) return;
    host.replaceChildren(section('Gider türleri', help(`Gider türleri alınamadı: ${error.message}`)));
    return;
  }
  if (!current()) return;
  const rows = report?.satirlar || [];
  const channelNames = rows[0]?.kanallar?.map(k => k.kanal) || [];
  const expense = value => moneyNode(-Number(value || 0), Number(value) > 0 ? 'negative' : '');
  const posText = giderTuruPosMetni(report?.pos);
  host.replaceChildren(
    section(
      'Gider türleri',
      h(
        'div',
        { class: 'stack' },
        report?.uyari && h('div', { class: 'notice', role: 'status' }, report.uyari),
        rows.length
          ? table(
              ['Tür', ...channelNames, 'Ortak gider', 'Genel kasa', 'Dağılım bekleyen', 'Toplam'],
              rows.map(r => [
                r.ad || giderTuruAdi(r.tur),
                ...channelNames.map((_, index) => expense(r.kanallar?.[index]?.tutar)),
                expense(r.ortak),
                expense(r.genel),
                expense(r.dagilimBekleyen),
                expense(r.toplam),
              ]),
              'Aylık gider türleri',
              Array.from({ length: channelNames.length + 4 }, (_, index) => index + 1)
            )
          : help('Bu ay için gider yok.'),
        posText && h('p', { class: 'plan-note' }, posText)
      )
    )
  );
}
async function renderTransactions(generation, filters = {}) {
  const request = ++transactionsRequest;
  const current = () => generation === renderId && request === transactionsRequest;
  page(
    'İşlemler',
    'Genel kasa gider kayıtları',
    runtime.saltOkunur
      ? []
      : [
          act('Gider raporu indir', async () => {
            state.channels = await api('/api/kanallar');
            exportDialog();
          }),
          ...cashActions(),
        ]
  );
  const start = filters.baslangic || today().slice(0, 8) + '01';
  const end = filters.bitis || today();
  const pageUrl = cursor => {
    const query = new URLSearchParams({ baslangic: start, bitis: end, limit: String(TRANSACTION_PAGE_SIZE) });
    if (filters.kanal) query.set('kanal', filters.kanal);
    if (filters.cari) query.set('cari', filters.cari);
    if (filters.giderTuru) query.set('giderTuru', filters.giderTuru);
    if (cursor) query.set('imlec', cursor);
    return `/api/islemler/sayfa?${query}`;
  };
  let first, channels;
  try {
    [first, channels] = await Promise.all([api(pageUrl()), api('/api/kanallar')]);
  } catch (error) {
    if (!current()) return;
    throw error;
  }
  if (!current()) return;
  state.channels = channels;
  const form = h(
    'form',
    { class: 'filter-period' },
    field('Başlangıç', input('baslangic', start, { type: 'date', required: true })),
    field('Bitiş', input('bitis', end, { type: 'date', required: true })),
    field(
      'Kanal',
      select(
        'kanal',
        [
          { value: '', label: 'Tüm kanallar' },
          ...channels.map(c => ({ value: c.ad, label: c.ad })),
          { value: 'Ortak', label: 'Ortak' },
          { value: 'Dağılım bekliyor', label: 'Dağılım bekliyor' },
        ],
        filters.kanal
      )
    ),
    field('Gider türü', giderTuruSelect('giderTuru', filters.giderTuru || '', { filter: true })),
    field('Açıklama / ödeme yapılan yer', input('cari', filters.cari || '', { type: 'search' })),
    h('button', { type: 'submit', class: 'button' }, 'Listele')
  );
  form.addEventListener('submit', event => {
    event.preventDefault();
    const data = values(form);
    run(form.querySelector('button'), async () => {
      if (data.baslangic > data.bitis) throw new Error('Bitiş tarihi başlangıçtan önce olamaz.');
      await renderTransactions(generation, data);
    });
  });
  const expenses = [...first.kayitlar];
  let cursor = first.sonrakiImlec;
  let hasMore = first.devamVar;
  const count = h('p', { class: 'plan-note', role: 'status', 'aria-live': 'polite' });
  const list = h('div');
  // Türünü değiştir yalnız türü yazar; tam düzenlemesi kapalı (ekstre, alış, aylık gider) kayıtta da çalışır.
  const typeButton = e => button('Türünü değiştir', () => giderTuruDialog(e), 'small');
  const draw = () => {
    // Eski web listesinin tarih/kimlik sırası korunur; sunucunun imleci yenileri önce döndürür.
    const rows = [...expenses]
      .sort((a, b) => a.tarih.localeCompare(b.tarih) || a.id - b.id)
      .map(e => [
        dateText(e.tarih),
        h('span', {}, e.cari, e.not && h('small', { class: 'table-sub' }, e.not)),
        h('span', {}, e.kanal, e.alisId && h('small', { class: 'table-sub' }, `Alış #${e.alisId}`)),
        { Cari: 'Diğer gider', SabitGider: 'Sabit gider', KrediKarti: 'Kredi kartı' }[e.tip] || e.tip,
        giderTuruAdi(e.giderTuru),
        moneyNode(e.tutarTl),
        e.ekstreKayitId
          ? h(
              'div',
              {},
              help('Ekstre / Hareket Yükle bölümünden yönetilir.'),
              canEditCash() && button('Kaynak belgeyi aç', () => navigate('imports', { kayitId: e.ekstreKayitId }), 'small'),
              canEditCash() && typeButton(e)
            )
          : e.aylikGiderOdemeId
            ? h(
                'div',
                {},
                help('Aylık Giderler bölümünden yönetilir.'),
                !runtime.saltOkunur && button('Aylık Giderler’i aç', () => navigate('monthly-expenses'), 'small'),
                canEditCash() && typeButton(e)
              )
            : canEditCash()
              ? e.alisId
                ? h(
                    'div',
                    { class: 'row-actions' },
                    button('Alışı aç', () => navigate('purchase', e.alisId), 'small'),
                    typeButton(e)
                  )
                : h(
                    'div',
                    { class: 'row-actions' },
                    act('Düzenle', () => expenseDialog(e), 'small'),
                    typeButton(e),
                    button('Sil', () => deleteExpense(e), 'small danger')
                  )
              : '',
      ]);
    list.replaceChildren(
      expenses.length
        ? table(['Tarih', 'Açıklama', 'Kanal', 'Çeşit', 'Gider türü', 'Tutar', ''], rows, 'Gider kayıtları')
        : empty('Bu aralıkta gider yok', 'Tarih, kanal veya açıklama filtresini değiştirerek diğer kayıtları görebilirsiniz.')
    );
    count.textContent = `${expenses.length} işlem gösteriliyor · Gösterilen tutar toplamı ${money(sumCents(expenses.map(e => e.tutarTl)) / 100)}${hasMore ? ' · Daha eski kayıtlar var.' : ''}`;
    count.hidden = !hasMore;
    more.hidden = !hasMore;
  };
  const more = act(
    'Daha eski işlemleri yükle',
    async () => {
      try {
        const next = await api(pageUrl(cursor));
        if (!current()) return;
        expenses.push(...next.kayitlar);
        cursor = next.sonrakiImlec;
        hasMore = next.devamVar;
        draw();
      } catch (error) {
        if (current()) throw error;
      }
    },
    'small'
  );
  $('#view').replaceChildren(
    form,
    h(
      'p',
      { class: 'plan-note' },
      'Kanal filtresi ilgili giderin tam tutarını gösterir; çok kanallı bir ödemenin kanal payı toplamı değildir. Alışa bağlı ödemeler alış kaydından düzeltilir.'
    ),
    count,
    list,
    more
  );
  draw();
}
async function incomeDialog(periodStart = null) {
  // Dönem listesi pencerenin verisidir: ekran sinyaline bağlanmaz, pencere açılırken başka ekrana geçilse de pencere açılır.
  const [weeks, channels] = await Promise.all([api('/api/rapor/haftalik', { screen: false }), api('/api/kanallar')]);
  if (!weeks.length) throw new Error('Gelir girmek için geçerli kasa dönemi gerekir.');
  const initial = periodStart || currentPeriod(weeks).donem.start;
  const period = select(
    'donemStart',
    [...weeks].reverse().map(w => ({ value: w.donem.start, label: `${dateText(w.donem.start)} – ${dateText(w.donem.end)}` })),
    initial
  );
  const channel = select('kanal', [{ value: '', label: 'Kanal seçin' }, ...channels.map(c => ({ value: c.ad, label: c.ad }))], '', {
    required: true,
  });
  const total = signedAmountField('tutarTl', 0, 'Bu dönem için toplam gelir (₺)');
  // Dönem gelirinin web POS ile gelen kısmı (ekstredeki web POS komisyonunun kanallara bölünmesine dayanak). Kayıtlı değerle
  // dolar; boş bırakılırsa 0 gönderilir.
  const webPos = input('webPosTutarTl', '', { inputmode: 'decimal' });
  const notice = h('div', { class: 'notice', role: 'status', 'aria-live': 'polite' });
  let incomes = [];
  let loading = false;
  let loadError = false;
  let version = 0;
  let form;
  const selectedChannel = () => channels.find(item => item.ad === channel.value);
  const fill = () => {
    const selected = incomeSelection(incomes, selectedChannel());
    const locked = loading || loadError || !channel.value || selected.readOnly;
    total.set(selected.total);
    total.setReadOnly(locked);
    const savedWebPos = incomeWebPos(incomes, selectedChannel());
    webPos.value = savedWebPos > 0 ? String(savedWebPos) : '';
    webPos.readOnly = locked;
    if (form) form.querySelector('button[type="submit"]').disabled = locked;
    notice.textContent = loading
      ? 'Dönem gelirleri yükleniyor…'
      : loadError
        ? 'Dönem gelirleri yüklenemedi. Başka dönem seçip yeniden deneyin; mevcut bilgilerle kayıt yapılamaz.'
        : selected.readOnly
          ? `Bu dönem ve kanal için ${selected.count} eski gelir kaydı var. Toplam ${money(selected.total)} kasaya dahildir. Geçmiş tutarları korumak için bu grup burada değiştirilemez. Başka dönem veya kanal seçerek normal gelir kaydı yapabilirsiniz.`
          : 'Buraya seçilen kanalın bu dönemdeki toplam gelirini yazın. Kayıt varsa yeni tutar öncekinin yerine geçer; üzerine eklenmez.';
  };
  const refresh = async () => {
    const generation = ++version;
    loading = true;
    loadError = true;
    incomes = [];
    fill();
    try {
      const data = await api(`/api/gelenler?donemStart=${period.value}`);
      if (generation === version) {
        incomes = data;
        loadError = false;
      }
    } finally {
      if (generation === version) {
        loading = false;
        fill();
      }
    }
  };
  period.addEventListener('change', () => run(null, refresh));
  channel.addEventListener('change', fill);
  await refresh();
  form = formDialog(
    'Kanal geliri gir',
    h(
      'div',
      { class: 'stack' },
      field('Kasa dönemi', period),
      field('Kanal', channel),
      total.node,
      field('Web POS ile gelen (₺)', webPos),
      notice
    ),
    'Dönem toplamını kaydet',
    async () => {
      if (loading || loadError) throw new Error('Dönem gelirleri yüklenmeden kayıt yapılamaz. Lütfen yeniden deneyin.');
      const selected = incomeSelection(incomes, selectedChannel());
      if (selected.readOnly) throw new Error('Bu eski gelir grubu geçmiş tutarları korumak için değiştirilemez.');
      const amountTl = total.read();
      const webPosTl = webPosInput(webPos.value, amountTl);
      await refreshOnConflict(
        () =>
          api('/api/gelenler', {
            method: 'PUT',
            body: {
              donemStart: period.value,
              kanal: channel.value,
              tutarTl: amountTl,
              surum: selected.surum,
              webPosTutarTl: webPosTl,
            },
          }),
        refresh
      );
      closeModal();
      toast('Kanal geliri kaydedildi.');
      await navigate(state.view);
    }
  );
  fill();
}
async function expenseDialog(expense = null) {
  // Yanıtı belirsiz kalan yeni gider, pencere kapatılıp açılsa da aynı istek kimliğiyle yinelenir.
  // İçerik değiştirilirse sunucu kaydedilmiş ilk isteğe karşı 409 verir; başarı kesinleşince anahtar temizlenir.
  const identity = requestIdentity({ storageKey: 'kasa:gider-olustur:v1', retainOnChange: true });
  const recovery = h(
    'div',
    { class: 'notice', hidden: true },
    help('Önce İşlemler listesinden önceki kaydın oluşup oluşmadığını kontrol edin. Kayıt varsa yeni gider açmak ikinci kez yazabilir.'),
    button('Kontrol ettim, yeni gider başlat', () =>
      run(null, async () => {
        identity.clear();
        await expenseDialog();
      })
    )
  );
  const [channels, cards] = await Promise.all([api('/api/kanallar'), api('/api/kredikartlari')]);
  const type = select(
    'tip',
    [
      { value: 'Cari', label: 'Diğer gider' },
      { value: 'SabitGider', label: 'Sabit gider' },
      { value: 'KrediKarti', label: 'Kredi kartı gideri' },
    ],
    expense?.tip || 'Cari'
  );
  // K3: yeni kredi kartı gideri yalnız yeni takipteki, yeni kullanıma açık bir karta bağlanır. Düzenlenen eski kredi kartı kaydı
  // kendi (eski) kartıyla ya da kartsız kalabilir: tutar/not düzeltilir; yalnız o seçenek ayrıca listelenir.
  const tracked = cards.filter(k => k.yeniTakip && k.aktif);
  const oldCardExpense = expense?.tip === 'KrediKarti' ? expense : null;
  const cardlessOld = Boolean(oldCardExpense) && oldCardExpense.krediKartiId == null;
  const oldCard =
    oldCardExpense && oldCardExpense.krediKartiId != null && !tracked.some(k => k.id === oldCardExpense.krediKartiId)
      ? { value: oldCardExpense.krediKartiId, label: `${cards.find(k => k.id === oldCardExpense.krediKartiId)?.ad || 'Kart'} (eski kayıt)` }
      : null;
  const cardRequired =
    'Kredi kartı gideri için yeni takipteki bir kart seçin. Kart eski takipteyse önce kart ekranından yeni takibe geçirin.';
  const card = select(
    'krediKartiId',
    [
      { value: '', label: cardlessOld ? '— Kartsız eski kayıt —' : 'Kart seçin' },
      ...tracked.map(k => ({ value: k.id, label: k.ad })),
      ...(oldCard ? [oldCard] : []),
    ],
    expense?.krediKartiId
  );
  const cardField = field(
    'Kredi kartı',
    card,
    !tracked.length && !oldCardExpense
      ? help('Takipte kart yok. Kredi Kartları bölümünden kart ekleyin ya da eski kartı yeni takibe geçirin.')
      : null
  );
  // gap-coklu-giris-cift-sayim-mutabakat-6: taksit yalnız yeni kart giderinde; düzenlemede plan değişmez (ödenmemişse gider silinip yeniden girilir).
  const installments = installmentEditor();
  const installmentSync = () => {
    installments.node.hidden = Boolean(expense) || type.value !== 'KrediKarti' || !card.value;
  };
  card.addEventListener('change', installmentSync);
  const cardVisibility = () => {
    cardField.hidden = type.value !== 'KrediKarti';
    card.required = type.value === 'KrediKarti' && !cardlessOld;
    installmentSync();
  };
  type.addEventListener('change', cardVisibility);
  cardVisibility();
  const channel = select(
    'kanal',
    [
      { value: '', label: 'Kanal seçin' },
      ...channels.filter(c => c.aktif || c.ad === expense?.kanal).map(c => ({ value: c.ad, label: c.ad })),
      { value: 'Ortak', label: 'Ortak' },
    ],
    expense?.kanal || '',
    { required: true }
  );
  const total = signedAmountField('tutarTl', expense?.tutarTl ?? '', 'Tutar (₺)');
  // Gider türü yalnız sınıflandırmadır (tutarı değiştirmez). Kaynağından gelen tür (kart ödemesi, kredi taksidi, çek ödemesi) seçilemez:
  // formda salt okunur görünür, gövdede gönderilmez (sunucu kayıtlı türü korur); değiştirmek için listedeki "Türünü değiştir" kullanılır.
  const typeFromSource = Boolean(expense?.giderTuru) && !giderTuruSecilebilirMi(expense.giderTuru);
  const expenseType = typeFromSource ? null : giderTuruSelect('giderTuru', expense?.giderTuru || '');
  formDialog(
    expense ? 'Gideri düzenle' : 'Gider kaydet',
    h(
      'div',
      { class: 'stack' },
      field('Açıklama / ödeme yapılan yer', input('cari', expense?.cari || '', { required: true, maxlength: 200 })),
      h(
        'div',
        { class: 'form-grid' },
        field('Tarih', input('tarih', expense?.tarih || today(), { type: 'date', required: true })),
        total.node,
        field('Kanal', channel),
        field('Gider çeşidi', type),
        expenseType
          ? field('Gider türü', expenseType)
          : help(
              `Gider türü: ${giderTuruAdi(expense.giderTuru)}. Bu tür kaydın kaynağından gelir; listedeki “Türünü değiştir” ile değiştirilir.`
            )
      ),
      cardField,
      installments.node,
      field('Not', h('textarea', { name: 'not', maxlength: 2000 }, expense?.not || '')),
      help(
        'Alış olarak kaydettiğiniz ödemenin ikinci bir giderini oluşturmayın. O alışın içinden ödeme ekleyin veya mevcut gideri bağlayın.'
      ),
      recovery
    ),
    'Gideri kaydet',
    async form => {
      const data = values(form);
      if (data.tip === 'KrediKarti' && !card.value && !cardlessOld)
        throw Object.assign(new Error(cardRequired), { fields: { krediKartiId: cardRequired } });
      const body = {
        tarih: data.tarih,
        cari: data.cari.trim(),
        tutarTl: total.read(),
        kanal: data.kanal,
        tip: data.tip,
        not: data.not.trim() || null,
        giderTuru: expenseType ? expenseType.value : null,
        krediKartiId: data.tip === 'KrediKarti' ? optionalId(card.value) : null,
        ...installments.read(data.tarih),
        surum: expense?.surum ?? 0,
      };
      if (
        !expense &&
        !(await confirmSimilar(
          form,
          { tur: 'Gider', tarih: body.tarih, tutar: body.tutarTl, krediKartiId: body.krediKartiId, kanal: body.kanal, alisId: null },
          body
        ))
      )
        return;
      try {
        await refreshOnConflict(
          () =>
            api(expense ? `/api/islemler/${expense.id}` : '/api/islemler', {
              method: expense ? 'PUT' : 'POST',
              body: expense ? body : identity(body),
            }),
          () => navigate(state.view)
        );
      } catch (error) {
        if (!expense && error?.status === 409 && error.code === 'ISTEK_KIMLIGI_CAKISMASI' && form.isConnected) recovery.hidden = false;
        throw error;
      }
      if (!expense) identity.clear();
      closeModal();
      toast('Gider kaydedildi.');
      await navigate(state.view);
    }
  );
}
// "Türünü değiştir": yalnız türü yazar (tutar, kanal ve tarih değişmez); ekstreden, alıştan ya da aylık giderden gelen ve tam düzenlemesi kapalı
// kayıtta da çalışır. Kayıt arada başka yerde değiştiyse (409) ileti formda görünür ve liste güncel kayıtlarla yenilenir.
function giderTuruDialog(expense) {
  requireEditor();
  const identity = requestIdentity();
  const control = giderTuruSelect('giderTuru', giderTuruSecilebilirMi(expense.giderTuru) ? expense.giderTuru : '');
  formDialog(
    'Gider türünü değiştir',
    h(
      'div',
      { class: 'stack' },
      h(
        'p',
        { class: 'plain-note' },
        `${dateText(expense.tarih)} tarihli “${expense.cari}” gideri (${money(expense.tutarTl)}). Şimdiki tür: ${giderTuruAdi(expense.giderTuru)}.`
      ),
      field('Gider türü', control),
      help('Tür yalnız sınıflandırmadır; tutar, kanal, tarih ve kasa sonuçları değişmez.')
    ),
    'Türü kaydet',
    async () => {
      requireEditor();
      await refreshOnConflict(
        () =>
          api(`/api/islemler/${expense.id}/gider-turu`, {
            method: 'PUT',
            body: identity({ giderTuru: control.value, surum: expense.surum }),
          }),
        () => navigate(state.view)
      );
      closeModal();
      toast('Gider türü değiştirildi.');
      await navigate(state.view);
    }
  );
}
function deleteExpense(expense) {
  formDialog(
    'Gideri sil',
    h(
      'p',
      { class: 'plain-note' },
      `${dateText(expense.tarih)} tarihli “${expense.cari}” gideri (${money(expense.tutarTl)}) silinecek ve kasa sonuçları güncellenecek.`
    ),
    'Gideri sil',
    async () => {
      await refreshOnConflict(
        () => api(`/api/islemler/${expense.id}?surum=${expense.surum}`, { method: 'DELETE' }),
        () => navigate('transactions')
      );
      closeModal();
      toast('Gider silindi.');
      await navigate('transactions');
    },
    { danger: true }
  );
}
// Tamamlanmış ayların kanal kümesi (Ortak gider dağılımı ve rapor satırları) sunucuda dondurulur: kanal eklemek, pasife almak ve
// sırasını değiştirmek ay kilidi varken de serbesttir, yalnız açılış devri kilitte değişmez. Kilit notu formda gösterilir.
function channelDialog(channel = null, lockedUntil = null) {
  const opening = signedAmountField('acilisDevri', channel?.acilisDevri ?? 0, 'Açılış devri (₺)');
  const lockNote =
    lockedUntil &&
    h(
      'p',
      { class: 'notice' },
      `${dateText(lockedUntil)} dahil aylar kilitli. ${channel ? 'Kanal adı, aktifliği ve sırası değiştirilebilir; açılış devri değiştirilemez.' : 'Yeni kanal açılış devri 0 ile eklenir; aktif ya da pasif olabilir.'}`
    );
  formDialog(
    channel ? `${channel.ad} · Kanalı düzenle` : 'Kanal ekle',
    h(
      'div',
      { class: 'stack' },
      field('Kanal adı', input('ad', channel?.ad || '', { required: true, maxlength: 200 })),
      h(
        'div',
        { class: 'form-grid' },
        opening.node,
        field(
          'Görüntüleme sırası',
          input('sira', channel?.sira ?? state.channels.length, { required: true, type: 'number', step: 1, min: 0 })
        )
      ),
      h('label', {}, input('aktif', '1', { type: 'checkbox', checked: channel?.aktif ?? true }), 'Kanal aktif'),
      lockNote,
      help(
        'Geçmiş kayıtları olan kanalı silmek yerine pasife alın. Ortak giderler aylık raporda o ayın aktif kanallarına sıralarına göre bölünür. Tamamlanmış ayların kanal kümesi dondurulur: kanal eklemek, pasife almak ya da sırasını değiştirmek yalnız içinde bulunulan ve sonraki ayların Ortak dağılımını etkiler, tamamlanmış ayların raporu değişmez; bu değişiklikler ay kilidi varken de yapılabilir. Açılış devri takip başlangıcından itibaren kanal bakiyesini değiştirir; ay kilidi varken değiştirilemez.'
      ),
      channel &&
        button(
          'Kanalı sil',
          () =>
            formDialog(
              'Kanalı sil',
              h(
                'p',
                { class: 'plain-note' },
                `${channel.ad} kanalı silinecek; tanımlıysa kasa alt sınırı da silinir. Geçmiş kaydı varsa ya da tamamlanmış bir ayın kanal kümesinde yer alıyorsa silinemez; pasife alabilirsiniz.`
              ),
              'Kanalı sil',
              async () => {
                await api(`/api/kanallar/${channel.id}`, { method: 'DELETE' });
                closeModal();
                toast('Kanal silindi.');
                await navigate('tools');
              },
              { danger: true }
            ),
          'danger small'
        )
    ),
    'Kanalı kaydet',
    async form => {
      const data = values(form);
      await refreshOnConflict(
        () =>
          api(channel ? `/api/kanallar/${channel.id}` : '/api/kanallar', {
            method: channel ? 'PUT' : 'POST',
            body: {
              ad: data.ad.trim(),
              aktif: Boolean(data.aktif),
              sira: Number(data.sira),
              acilisDevri: opening.read(),
              surum: channel?.surum ?? 0,
            },
          }),
        () => navigate('tools')
      );
      closeModal();
      toast('Kanal kaydedildi.');
      await navigate('tools');
    }
  );
}
function openingDialog(settings) {
  const opening = signedAmountField('kasaAcilisDevri', settings.kasaAcilisDevri, 'Genel kasa açılış devri (₺)');
  formDialog(
    'Kasa başlangıcını düzenle',
    h(
      'div',
      { class: 'stack' },
      field('Takip başlangıcı', input('takipBaslangic', settings.takipBaslangic, { type: 'date', required: true })),
      opening.node,
      help('Hareketler kaydedildikten sonra takip başlangıcı değiştirilemez. Açılış devri, tüm sonraki genel kasa bakiyelerini etkiler.')
    ),
    'Başlangıcı kaydet',
    async form => {
      const data = values(form);
      await refreshOnConflict(
        () =>
          api('/api/ayarlar', {
            method: 'PUT',
            body: { takipBaslangic: data.takipBaslangic, kasaAcilisDevri: opening.read(), surum: settings.surum ?? 0 },
          }),
        () => navigate('tools')
      );
      closeModal();
      toast('Kasa başlangıcı kaydedildi.');
      await navigate('tools');
    }
  );
}
function viewerPasswordDialog() {
  formDialog(
    'İzleyici şifresi',
    h(
      'div',
      { class: 'stack' },
      field(
        'Yeni izleyici şifresi',
        input('yeniSifre', '', { type: 'password', required: true, minlength: 12, maxlength: 1024, autocomplete: 'new-password' }),
        help('En az 12 karakter kullanın.')
      ),
      help('İzleyici kasaları ve raporları okuyabilir; kayıtları değiştiremez. Şifre değişince eski izleyici oturumları kapanır.')
    ),
    'Şifreyi kaydet',
    async form => {
      const data = values(form);
      const rule = viewerPasswordError(data.yeniSifre);
      if (rule) throw Object.assign(new Error(rule), { fields: { yeniSifre: rule } });
      await api('/api/ayarlar/izleyici-sifre', { method: 'PUT', body: { yeniSifre: data.yeniSifre } });
      closeModal();
      toast('İzleyici şifresi güncellendi. Eski izleyici oturumları kapandı.');
      await navigate('tools');
    }
  );
}
function download(blob, name) {
  const url = URL.createObjectURL(blob);
  const link = h('a', { href: url, download: name });
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 30000);
}
function safeExternalLink(url, title) {
  if (!url) return null;
  try {
    const parsed = new URL(url, location.origin);
    if (parsed.protocol !== 'https:' && parsed.origin !== location.origin) return null;
    return h('a', { class: 'button', href: parsed.href, rel: 'noopener', target: '_blank' }, title);
  } catch {
    return null;
  }
}
function passwordDialog() {
  formDialog(
    'Şifremi değiştir',
    h(
      'div',
      { class: 'stack' },
      field(
        'Mevcut şifre',
        input('mevcutSifre', '', { type: 'password', required: true, maxlength: 1024, autocomplete: 'current-password' })
      ),
      field(
        'Yeni şifre',
        input('yeniSifre', '', { type: 'password', required: true, minlength: 12, maxlength: 1024, autocomplete: 'new-password' }),
        help('En az 12 karakter kullanın.')
      ),
      field(
        'Yeni şifreyi tekrar girin',
        input('tekrar', '', { type: 'password', required: true, minlength: 12, maxlength: 1024, autocomplete: 'new-password' })
      )
    ),
    'Şifreyi değiştir',
    async form => {
      const data = values(form);
      repeatedPassword(data);
      await api('/api/auth/sifre', { method: 'POST', body: { mevcutSifre: data.mevcutSifre, yeniSifre: data.yeniSifre } });
      clearSession();
      toast('Şifreniz değişti. Yeni şifrenizle giriş yapın.');
    }
  );
}
function recoveryCodeDialog() {
  formDialog(
    'Kurtarma kodu oluştur',
    h(
      'div',
      { class: 'stack' },
      help('Yeni kod oluşturulunca önceki kod geçersiz olur. Kod yalnız bu ekranda bir kez gösterilir.'),
      field(
        'Mevcut şifre',
        input('mevcutSifre', '', { type: 'password', required: true, maxlength: 1024, autocomplete: 'current-password' })
      )
    ),
    'Kodu oluştur',
    async form => {
      const result = await api('/api/auth/kurtarma-kodu', { method: 'POST', body: values(form) });
      const code = h('code', { class: 'recovery-code', tabindex: '0' }, result.kod);
      openModal(
        'Kurtarma kodunuzu saklayın',
        h(
          'div',
          { class: 'stack' },
          h(
            'div',
            { class: 'notice' },
            'Bu kod bir kez gösterilir ve yalnız bir kurtarma işleminde kullanılabilir. Pencereyi kapatmadan önce güvenli bir yere kaydedin.'
          ),
          code,
          act('Kodu kopyala', async () => {
            if (!navigator.clipboard) throw new Error('Tarayıcı kopyalamaya izin vermiyor. Kodu seçip elle kopyalayabilirsiniz.');
            await navigator.clipboard.writeText(code.textContent);
            toast('Kurtarma kodu kopyalandı.');
          }),
          button('Kodu sakladım, kapat', closeModal, 'primary')
        )
      );
      setModalCleanup(() => {
        code.textContent = '';
        result.kod = '';
      });
    }
  );
}
function buyerDialog(buyer = null) {
  formDialog(
    buyer ? `${buyer.ad} · Alıcı hesabı` : 'Alıcı hesabı ekle',
    h(
      'div',
      { class: 'stack' },
      field('Ad soyad', input('ad', buyer?.ad || '', { required: true, maxlength: 200 })),
      field(
        'Kullanıcı adı',
        input('kullanici', buyer?.kullanici || '', {
          required: true,
          minlength: 3,
          maxlength: 64,
          pattern: '[a-z0-9._-]{3,64}',
          autocomplete: 'off',
        }),
        help('Küçük harf, sayı, nokta, tire ve alt çizgi kullanabilirsiniz.')
      ),
      field(
        buyer ? 'Yeni şifre (değiştirmeyecekseniz boş bırakın)' : 'İlk giriş şifresi',
        input('sifre', '', { type: 'password', required: !buyer, minlength: 8, maxlength: 1024, autocomplete: 'new-password' })
      ),
      buyer && h('label', {}, input('aktif', '1', { type: 'checkbox', checked: buyer.aktif }), 'Hesap aktif'),
      help('Alıcı yalnız kendi alışlarını ve belgelerini görür. Mali yönetim ekranlarına erişemez.')
    ),
    'Hesabı kaydet',
    async form => {
      const data = values(form);
      await api(buyer ? `/api/alicilar/${buyer.id}` : '/api/alicilar', {
        method: buyer ? 'PUT' : 'POST',
        body: {
          ad: data.ad.trim(),
          kullanici: data.kullanici.trim(),
          sifre: data.sifre || null,
          aktif: buyer ? Boolean(data.aktif) : true,
        },
      });
      closeModal();
      toast('Alıcı hesabı kaydedildi.');
      await navigate('tools');
    }
  );
}
function exportDialog() {
  const firstDay = today().slice(0, 8) + '01';
  formDialog(
    'Gider raporu hazırla',
    h(
      'div',
      { class: 'stack' },
      h(
        'div',
        { class: 'form-grid' },
        field('Başlangıç', input('baslangic', firstDay, { type: 'date', required: true })),
        field('Bitiş', input('bitis', today(), { type: 'date', required: true }))
      ),
      field(
        'Kanal',
        select('kanal', [
          { value: '', label: 'Tüm kanallar' },
          ...state.channels.map(c => ({ value: c.ad, label: c.ad })),
          { value: 'Dağılım bekliyor', label: 'Dağılım bekliyor' },
        ])
      ),
      field(
        'Dosya biçimi',
        select(
          'bicim',
          [
            { value: 'xlsx', label: 'Excel çalışma kitabı (.xlsx)' },
            { value: 'csv', label: 'CSV veri dosyası (.csv)' },
            { value: 'html', label: 'Yazdır / PDF olarak kaydet' },
          ],
          'xlsx'
        )
      ),
      help(
        'Raporda gerçek gider tutarı bir kez listelenir. Kanal filtresi ödeme payını değil, o kanalla ilişkili ödemenin tam tutarını getirir.'
      )
    ),
    'Raporu aç / indir',
    async form => {
      const data = values(form);
      if (data.baslangic > data.bitis) throw new Error('Bitiş tarihi başlangıçtan önce olamaz.');
      const url = `/api/disari-aktar?${new URLSearchParams(data)}`;
      if (data.bicim === 'html') {
        const link = h('a', { href: url, target: '_blank', rel: 'noopener' });
        document.body.append(link);
        link.click();
        link.remove();
        toast('Rapor yeni sekmede açılıyor. Yazdır menüsünden PDF olarak kaydedebilirsiniz.');
      } else {
        const blob = await api(url, { binary: true });
        download(blob, `kasa-gider-${data.baslangic}-${data.bitis}.${data.bicim}`);
      }
      closeModal();
    }
  );
}

// The session is carried only by the HttpOnly cookie. No credential or token is persisted here.
// Tanıdık cihaz belirteci de yalnız rol başına HttpOnly __Host-kasa_cihaz_<rol> çerezindedir: sunucu girişte ve /api/auth/me doğrulamasında yeniler, tarayıcı girişte kendisi gönderir, betik okumaz ve başlığa eklemez.
runtimeReady
  .then(() => {
    $('#recover-open').hidden = runtime.saltOkunur;
    if (runtime.saltOkunur) {
      $('#login-description').textContent = 'Canlı kasa kayıtlarını görüntülemek için giriş yapın.';
      $('#login-help').textContent =
        'İzleyici girişi için kullanıcı adını boş bırakıp size verilen şifreyi kullanın. Bu sürüm yalnız kasa görüntüleme içindir.';
    }
    return api('/api/auth/me')
      .then(user => enter(user.rol))
      .catch(() => {
        clearSession();
        $('#login-form input').focus();
      });
  })
  .catch(error => {
    $('#login-screen').hidden = false;
    $('#login-form').hidden = true;
    $('#recover-open').hidden = true;
    $('#login-description').textContent = error.message || 'Kasa ayarı yüklenemedi. Sayfayı yenileyin.';
  });

// Testlerin (Kasa.Api.Ui.Tests) doğrudan çalıştırdığı iç işlevler ve ekran modülleri. Tarayıcıda giriş modülünün dışa açtığı
// adları içe aktaran yoktur; davranışı değiştirmez.
export {
  navigate,
  toast,
  incomeDialog,
  expenseDialog,
  paymentDialog,
  paymentRow,
  cancelPayment,
  financeUi,
  notificationUi,
  monthlyUi,
  cashControlsUi,
  statementImportUi,
  renderMonthly,
  clearSession,
  passwordDialog,
  recoveryCodeDialog,
  viewerPasswordDialog,
  channelDialog,
  openingDialog,
  documentDialog,
};
