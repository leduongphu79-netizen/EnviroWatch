# Prompt: Environmental API — Phase 1

Nhiem vu: Phase 1 cho ENVIRONMENTAL API SERVICE (cong 5002, database environmental_db).
Lam theo buoc. DUNG lai o moi cho ghi DUNG va cho toi duyet truoc khi di tiep.

## QUY TAC (giong cac service truoc, khong duoc bo qua)

1. Chi thao tac trong thu muc du an da duoc cap quyen. File tam chi o `.tmp/`, don dung
   file minh tao.
2. Truoc khi cai package: bao ten + dung luong du kien, roi CHO toi dong y.
3. Khong tu cai phan mem hoac cong cu vao he thong. Ke ca cong cu cuc bo nhu `dotnet-ef`
   cung phai hoi truoc.
4. Test phai co lap khoi service dang chay: database rieng `environmental_test_<guid>`,
   virtual host RabbitMQ rieng `envirowatch-test-<guid>`, don sach sau khi chay. Day la
   bai hoc tu loi that cua Alert.
5. Khong doc / in / copy noi dung `.env`. Chi duoc kiem tra set / not-set. KHONG dung
   `docker compose config` vi lenh do in ra gia tri da giai.
6. Khong `git push`. Toi tu push.
7. Khong sua `EnviroWatch.Contracts` da dong bang (3 event record, EnviroMetrics,
   RegionCatalog, scheme Guid). Neu thay thieu truong thi DUNG va hoi, khong tu them.
8. Commit nho, tach theo buoc, message neu ro buoc.
9. Bao thang nhung gi chua chac hoac chua kiem chung. Neu mot yeu cau khong the dat duoc
   thi noi ro va de xuat phuong an khac, TUYET DOI khong viet test gia pass.
10. Khong dung Dockerfile hoac code cua service khac bang cach copy mu; doc de hieu khuon
    mau roi viet cho service nay.

## BUOC 0 — Doc ngu canh (khong sua gi)

Doc:
- `CLAUDE.md`
- `docs/ingestion-service-design.md` va `docs/notification-service-design.md` (lam khuon mau
  cho cach viet tai lieu thiet ke)
- `docs/alert-service-design.md` (phan luoc do bang + bootstrapper)
- Project `src/Services/Environmental/EnviroWatch.Environmental.Api` va project test cua no
- `src/Services/Alert/EnviroWatch.Alert.Worker/` — doc ky `Data/AlertDbBootstrapper.cs`,
  `Messaging/MeasurementRecordedConsumer.cs`, `Domain/MetricCatalog.cs` lam khuon mau
- `EnviroWatch.Contracts`: `Events/MeasurementRecorded.cs`, `Metrics/EnviroMetrics.cs`,
  `Regions/RegionCatalog.cs`
- `prototype/src/metrics.js` (dai phan loai), `prototype/src/store.js`,
  `prototype/src/server.js` (hinh dang API REST), `prototype/src/fires.js`
- `docker-compose.yml` phan `environmental-api`

Sau do tom tat dung 10 dong: da co gi, thieu gi, va khuon mau nao se tai su dung.
Khong sua file nao o buoc nay.

## BUOC 1 — Tai lieu thiet ke, roi DUNG

Viet `docs/environmental-api-design.md`. Moi muc phai co: de xuat + ly do + phuong an thay the.

a. **Consumer `MeasurementRecorded`** ghi vao bang `readings`
   (`region_id`, `metric`, `value`, `unit`, `source`, `timestamp`), khoa duy nhat
   `(region_id, metric, timestamp)`, idempotent bang `ON CONFLICT`. Phai chiu duoc message
   giao lai va den sai thu tu. Consumer la vo mong: metric la khong co trong
   `EnviroMetrics.All` hoac value khong huu han thi log roi bo qua, KHONG throw. De xuat co
   ghi theo lo hay khong, kem ly do.

b. **Gia tri hien tai**: bang `current_readings` rieng (upsert khi timestamp moi hon) hay
   truy van ban ghi moi nhat tu `readings`. So sanh hai phuong an theo: do phuc tap, chi phi
   truy van khi 28 vung x 13 metric, va hanh vi khi message den sai thu tu.

c. **Diem cuoi REST** duoi `/api/v1/`:
   - `regions` — 28 vung tu RegionCatalog
   - `metrics` — 13 metric kem don vi va dai phan loai
   - `regions/{slug}/current` — 13 metric moi nhat, kem `source` va `category`
   - `regions/{slug}/history?metric=&hours=` — chuoi thoi gian, co gop theo bucket
   - `map` — 28 vung: toa do, aqi, category, so alert dang hoat dong
   - `health` — da co san tu Phase 0
   Validate dau vao: whitelist ten metric, gioi han `hours` va so diem tra ve, slug / Guid
   hop le. Loi tra dung ma HTTP (400 / 404), KHONG lo chi tiet noi bo ra ngoai.

d. **Phan loai category**: chuyen dai tu `prototype/src/metrics.js` sang C#, server tra ve
   category kem nhan va mau. Ghi RO trong tai lieu dai nao theo chuan (AQI / PM2.5 / PM10 theo
   US EPA; NO2 / SO2 / O3 theo European AQI theo gio; UV theo WHO) va dai nao chi la minh hoa
   tu dat (CO, temperature, humidity, rainfall, wind, noise) — phan sau can ra soat truoc khi nop.

e. **CAU HOI MO 1 — huong gio va lop diem chay.** Ban do prototype co hai lop nay, nhung
   `MeasurementRecorded` chi co 13 metric va khong mang hai thu nay. Neu cac phuong an:
   (i) mo phong tat dinh co nhan `simulated` ro rang trong phan hoi API nhu prototype dang lam;
   (ii) mo rong contract bang truong cong them o Phase 2.
   De xuat mot phuong an kem ly do. KHONG tu them truong vao contract.

f. **CAU HOI MO 2 — so alert cho endpoint `/map`.** Du lieu nay nam o `alert_db` cua Alert
   Service. Nguyen tac cua du an la moi service mot database va khong service nao doc bang cua
   service khac, va cac service khong goi HTTP truc tiep toi nhau. Neu cac phuong an:
   (i) Environmental tu dem bang cach consume them `AlertTriggered` / `CompositeAlertTriggered`
       va giu mot bang alert dem rieng — nhung luu y KHONG co `AlertResolved` nen so dem se
       khong bao gio giam; neu ro han che nay;
   (ii) Alert mo mot endpoint doc, Gateway tong hop, Vue goi hai noi;
   (iii) Phase 1 tra ve 0 hoac bo truong nay, hoan sang Phase 2.
   De xuat mot phuong an kem ly do, va DUNG cho toi quyet — khong tu chon.

g. **Xac thuc**: Identity chua co nen chua co JWT de kiem tra. De xuat Phase 1 cho cac diem
   cuoi doc la cong khai phia sau Gateway, va neu RO cach bat JWT sau nay ma khong phai viet
   lai (dat `[Authorize]` o dau, policy o dau, Gateway hay service).

h. **Giu du lieu**: 364 ban ghi moi 15 phut, khoang 35.000 dong moi ngay. Thiet ke chinh sach
   xoa hoac gop du lieu cu (bucket theo gio / ngay). CHI thiet ke o buoc nay, hoan phan cai dat.

i. **Tao bang**: dung khuon mau bootstrapper `CREATE TABLE IF NOT EXISTS` giong Alert va
   Notification, va giai thich vi sao KHONG dung `EnsureCreatedAsync` — database
   `environmental_db` da co bang `SchemaMarkers` tu Phase 0 nen `EnsureCreated` se khong tao
   bang moi (day la cai bay da gap that voi `alert_db`). Neu cac chi muc can cho truy van lich su.

j. **Ke hoach test va ke hoach kiem chung end-to-end.**

Ket thuc tai lieu bang danh sach **cau hoi mo danh so**, moi cau kem mot de xuat mac dinh.
Commit tai lieu, roi DUNG.

## BUOC 2 — Logic + test (sau khi toi duyet Buoc 1), roi DUNG

Viet theo khuon mau 4 tang: `Domain/` thuan khong biet ha tang, roi `Data/`, `Messaging/`,
`Hosting/`. Moi phu thuoc ngoai khai bao interface trong `Domain/` va co ban in-memory trong
`Domain/InMemory/`. Dung `TimeProvider`, khong goi `DateTime.UtcNow`. Log bang tham so co ten.
Chu thich noi "vi sao", khong noi "cai gi".

Pham vi: consumer idempotent, cac truy van, phan loai category, validation, endpoint test bang
`WebApplicationFactory`. Database rieng cho test, harness MassTransit trong bo nho, khong goi
mang that.

Test bat buoc co cac ca:
- message trung lap (cung `region_id` + `metric` + `timestamp`) khong tao dong thu hai
- message den sai thu tu khong lam `current` thut lui ve gia tri cu
- metric la, `hours` ngoai gioi han, slug khong ton tai, Guid sai dinh dang
- phan loai dung o bien cua TUNG dai, ca ranh gioi tren va duoi
- loi khong lo chi tiet noi bo trong phan hoi
- gop theo bucket tra dung so diem va dung gia tri trung binh

Bao lai: so test, danh sach file da doi, va dieu gi chua chac. Roi DUNG.

## BUOC 3 — Kiem chung tren container that. DUNG sau MOI giai doan

**3a.** Chay environmental-api voi postgres + rabbitmq that. Cho ingestion publish vai chu ky
(ha chu ky xuong 1 phut bang bien moi truong cua shell, KHONG sua `.env`, chinh lai sau).
Kiem: so dong trong `readings`, khong co dong trung, hang doi ton 0. DUNG va bao so lieu.

**3b.** Goi HTTP that bang curl. In ket qua `current`, `history`, `map` cho Ha Noi va Delhi.
Kiem ca loi: metric la (400), slug khong ton tai (404), `hours` qua lon (400). DUNG.

**3c.** End-to-end voi ingestion + alert + notification chay cung luc. Doi chieu: du lieu trong
`environmental_db` khop voi `region_readings` cua Alert. Don sach du lieu kich ban sau khi xong.
DUNG.

## Sau moi buoc

Bao: commit nao, bao nhieu test, dieu gi chua kiem chung. Cuoi cung cap nhat `CLAUDE.md`
(trang thai Environmental API, bang cong, quyet dinh da chot) trong mot commit RIENG.

Bat dau bang Buoc 0, roi lam Buoc 1 toi cho DUNG.
