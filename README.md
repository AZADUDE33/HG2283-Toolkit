<div align="center">

# HG2283 Toolkit 1.1

**Windows x64 · NVMe & SATA SMART · USB · Flash ID · Patriot P320**

[Скачать программу](https://github.com/AZADUDE33/HG2283-Toolkit/raw/refs/heads/main/portable/HG2283-Toolkit-1.1.0-win-x64.zip)　·　[Только HGScan](https://github.com/AZADUDE33/HG2283-Toolkit/raw/refs/heads/main/portable/HGScan-1.1.0-win-x64.zip)　·　[SHA-256](portable/SHA256SUMS.txt)　·　[English](#english)

</div>

Портативная диагностика SSD и HDD для Windows. Выберите накопитель и нажмите **Прочитать**. Программа покажет объём, версию прошивки, температуру и доступные показатели SMART. Данные остаются на компьютере. Фоновая служба и подключение к интернету не нужны.

![Выбор диска в HG2283 Toolkit. Демонстрация четырёх устройств с NVMe, SATA и USB](docs/disks.png)

| Возможности | HG2283 Toolkit | HGScan |
| --- | --- | --- |
| Выбор накопителя | Список в окне | Номер или код |
| Диагностика и SMART | Сводка и таблицы | Текстовый вывод |
| Прошивка | Просмотр версий и слотов | Текущая версия |
| Демо | Четыре примера | Один пример |
| Flash ID и экспериментальный F1 | Отдельные инструменты HG2283 | Отсутствуют |

## Быстрый старт

1. Распакуйте [ZIP для Windows x64](https://github.com/AZADUDE33/HG2283-Toolkit/raw/refs/heads/main/portable/HG2283-Toolkit-1.1.0-win-x64.zip). Нужен .NET Framework 4.8. Оба EXE не подписаны. Контрольные суммы опубликованы [отдельно](portable/SHA256SUMS.txt).
2. Откройте `HG2283-Toolkit.exe`. Выберите устройство в разделе **Накопители**. Для примера без запросов к дискам нажмите **Демо без дисков**.
3. На вкладке **SMART** проверьте предупреждения и статистику, на вкладке **Прошивка** посмотрите версии. Сохраните текстовый отчёт при необходимости.
4. После замены накопителя нажмите **Обновить список** и заново выберите устройство. Номер диска может измениться. Внутри программа сверяет путь и идентификаторы Windows.

Устройства WD_BLACK остаются в списке с заблокированным доступом. Обнаружение использует [интерфейсы Windows PnP](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/enumerating-installed-device-interface-classes) без открытия дисков. Запросы диагностики отправляются только выбранному устройству. Автоматического опроса нет.

![Обзор NVMe SMART и ресурса SSD на демонстрационных данных](docs/preview.png)

## Какие данные доступны

- **NVMe.** До 16 показателей, включая объём записанных данных, часы работы, резерв, долю израсходованного ресурса и ошибки. Используются [стандартные запросы Windows](https://learn.microsoft.com/en-us/windows/win32/fileio/working-with-nvme-devices) и [журнал NVMe SMART](https://learn.microsoft.com/en-us/windows/win32/api/nvme/ns-nvme-nvme_health_info_log).
- **SATA и ATA.** Если драйвер передаёт [прогноз отказа](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntddstor/ni-ntddstor-ioctl_storage_predict_failure) и корректную таблицу [ATA SMART](https://www.smartmontools.org/static/doxygen/structata__smart__attribute.html), показаны ID, текущее и худшее значения. Интерпретация зависит от производителя.
- **USB, UASP и другие интерфейсы.** Доступны свойства, которые передали Windows и драйвер. Версия и модель могут относиться к самому корпусу. Прочерк означает отсутствие данных. Служебные команды через мост не отправляются.
- **Слоты прошивки.** [Windows Firmware Info](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntddstor/ni-ntddstor-ioctl_storage_firmware_get_info) и журнал слотов NVMe дают сведения о версиях и состоянии. Поддержка обновления не гарантирует совместимость конкретного файла.

<details>
<summary><strong>Посмотреть SMART, слоты и Flash ID</strong></summary>

![Данные SMART](docs/smart.png)
![Слоты прошивки](docs/slots.png)
![Flash ID](docs/flash-id.png)

</details>

## HGScan для командной строки

[Скачать лёгкую сборку](https://github.com/AZADUDE33/HG2283-Toolkit/raw/refs/heads/main/portable/HGScan-1.1.0-win-x64.zip). Для неё достаточно одного `HGScan.exe`. В ней нет WPF, загрузчика F1 или функций записи на накопитель.

```powershell
.\HGScan.exe --list
.\HGScan.exe --demo
.\HGScan.exe --help
```

Используйте номер из свежего списка вместо `N` или короткий код вместо `XXXXXXXX`. Когда Windows не указывает номер, доступен выбор по коду. Программа отклонит неоднозначный выбор.

```powershell
.\HGScan.exe --disk N
.\HGScan.exe --id XXXXXXXX
```

## Сервисный режим HG2283

> [!CAUTION]
> **F1 стирает данные, может сбросить счётчики SMART и вывести SSD из строя.** Не запускайте его, если нужны файлы или если диск работает. Эта процедура проверена на одном SSD с помощью исходных скриптов. В новом приложении запись на физический SSD не испытывалась.

Живое чтение Flash ID требует проверенного HG2283 в ROM и Phison 1.5.0.0. Для автономного просмотра можно открыть 512-байтный ответ D2/90. Отображаются 64 позиции и [код производителя NAND](https://github.com/torvalds/linux/blob/master/drivers/mtd/nand/raw/internals.h). Импорт не открывает доступ к записи.

F1 рассчитан на **Patriot P320 1024 ГБ** с HG2283 и SK hynix V7 TLC, 16 CE. Нужны исходный профиль `APF1M3R1`, тот же слот M.2, ROM `APR1M1R0` и своя копия HG2283 MPTool HYV7 1.3.4. Используется более ранняя версия `APF1M3R0`. Не публикуйте личные файлы `.p320` и дампы. Драйверы, DLL и прошивка производителя исключены из поставки.

**[Ограничения, ход восстановления и проверка результата](docs/RECOVERY.md)**

## Сборка и проверки

PowerShell и штатный компилятор .NET Framework x64. Сторонние пакеты не скачиваются.

```powershell
.\build.ps1 -Preview
.\tests\benchmark.ps1
.\package.ps1
```

Сборка запускает автономные проверки декодеров, отказов, выбора устройства, смены сессии и всех семи экранов. Тест интерфейса использует синтетические данные. Сопоставление 142 запросов F1 с журналами исходной процедуры проводилось отдельно. Личные журналы в проект не входят.

## English

HG2283 Toolkit is a portable Windows drive selector and SMART reader for NVMe SSDs, SATA disks and USB enclosures. Data availability depends on the Windows driver and bridge. The UI is in Russian. Choose **Демо без дисков** to explore the app without issuing device commands. The separate **HGScan** CLI includes read-only diagnostics and no flashing code.

**F1 destroys all data and can permanently damage the SSD.** Experimental recovery is restricted to one Patriot P320 1 TB HG2283 HYV7 profile. Vendor files are not bundled. The original recovery scripts ran on one drive. The desktop firmware path was tested offline only.
