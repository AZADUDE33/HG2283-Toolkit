<div align="center">

<img src="docs/app.ico" width="48" alt="HG2283">

# HG2283 Toolkit · Patriot P320

**Windows x64 · NVMe SMART · Flash ID · ROM Mode · Experimental F1 recovery**

[Скачать ZIP](https://github.com/AZADUDE33/HG2283-Toolkit/raw/refs/heads/main/portable/HG2283-Toolkit-1.0.0-win-x64.zip)　·　[SHA-256](portable/SHA256SUMS.txt)　·　[Восстановление](docs/RECOVERY.md)　·　[English](#english)

</div>

Независимая утилита для диагностики и восстановления SSD **Patriot P320 1024 ГБ** с контроллером **HG2283** и памятью **SK hynix V7 TLC**. Показывает состояние NVMe, распознаёт 16 банков NAND и проверяет совместимость собственного пакета HG2283 MPTool HYV7.

![Демо диагностики Patriot P320, температура, резерв NAND и предупреждения SMART](docs/preview.png)

> [!CAUTION]
> **Прошивка F1 безвозвратно стирает все данные.** Она может вывести SSD из строя и обнулить часть счётчиков SMART. Если нужны файлы или накопитель работает, не запускайте F1.
>
> Исходная процедура проверена на одном SSD. Новый EXE прошёл автономные проверки. Запись этим EXE на физическом SSD ещё не проверялась.

## Начало работы

1. Распакуйте [портативную сборку](portable/) в отдельную папку. Понадобятся Windows x64 и .NET Framework 4.8. Установка программы не нужна. EXE не подписан.
2. Запустите `HG2283-Toolkit.exe` и нажмите **Демо**, чтобы посмотреть пример. Программа не отправляет команды при открытии.
3. Для диагностики подключите один поддерживаемый Patriot напрямую через M.2. Нажмите **Прочитать SSD**. Если Windows запрещает доступ, для работы с устройством могут потребоваться права администратора.
4. Проверьте предупреждения SMART, активный слот, температуру и ошибки носителя. **Экспорт отчёта** создаёт текстовый файл без серийного номера и EUI.

| Режим | Возможности | Требования |
| --- | --- | --- |
| Диагностика | Identify, SMART, слот прошивки, флаг защиты записи | Microsoft stornvme или проверенный Phison |
| Flash ID | Чтение D0 + D2/90 и карта CE. Просмотр 512-байтного файла отдельно | Для живого чтения нужны ROM и Phison. Служебные команды могут вызвать зависание |
| Проверка пакета | Сверка SHA-256 образа и DLL без исполнения кода производителя | Своя копия MPTool HYV7 1.3.4 |
| Прошивка F1 | APB, проверка платы и SDLL, стирание, Preformat, запись APF | Исходный профиль R1, та же плата и слот, проверенный ROM и Phison 1.5.0.0 |

<details>
<summary><strong>Посмотреть карту NAND и экран прошивки</strong></summary>

![Flash ID SK hynix V7 TLC на 16 CE](docs/flash-id.png)
![Проверки перед загрузкой APB](docs/firmware.png)

</details>

## Совместимость и ограничения

Сценарий F1 рассчитан на переход с `APF1M3R1` через ROM `APR1M1R0` и загрузчик `APB1M3R0` на более раннюю `APF1M3R0`. Проверенный Flash ID — `AD 7E 28 0B 00 C0 00 00` на 16 CE. Другие ревизии P320, USB-переходники и другие модели исключены из этого сценария. Программа не устанавливает драйверы и не меняет настройки подписи Windows.

До входа в ROM сохраните личный файл `.p320` в обычном режиме R1 на другом диске. Он привязан к пользователю Windows и содержит заводские идентификаторы. **Не публикуйте профиль или дампы.** При потере исходного профиля прошивка заблокирована. Прошивка производителя, MPTool и драйверы в дистрибутив не входят.

**[Прочитать о процедуре F1 и результатах первого восстановления →](docs/RECOVERY.md)**

## Сборка и тесты

В PowerShell из корня проекта выполните

```powershell
.\build.ps1 -Preview
.\build\HG2283-Toolkit.exe --demo
```

Скрипт использует локальный компилятор .NET Framework, собирает EXE и запускает автономный `--self-test`. Параметр `-Preview` обновляет три иллюстрации с демонстрационными данными. Загрузка зависимостей не требуется. Интерфейс командной строки не позволяет стирать или прошивать SSD.

При разработке 142 запроса отдельно сверены с журналами успешной процедуры, включая 12 частей APB и 16 частей APF. Проверены прерывания на каждом шаге. Приватные записи в репозиторий не включены, часть полей платы в тесте смоделирована.

## English

**HG2283 Toolkit** is an independent Windows NVMe SSD diagnostics and recovery utility for one Patriot P320 1 TB hardware profile. It reads SMART, identifies the active firmware slot and displays NAND Flash ID in ROM mode. The desktop UI is in Russian. Click **Демо** to explore synthetic data with device commands disabled.

The experimental M.2 recovery path requires your original APF1M3R1 profile, the verified Phison miniport and your own HG2283 MPTool 1.3.4 HYV7 package. **F1 erases all data and may permanently damage the SSD.** The original procedure worked on one drive. The desktop port was tested offline against saved traces. No vendor firmware, drivers or device dumps are distributed.
