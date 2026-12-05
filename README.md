# K-Lab — control your Pentax K200D from Windows

### ⬇ [Download K-Lab 0.10.3 for Windows (zip)](https://github.com/gvikiev/K-Lab-Open/releases/download/v0.10.3/K-Lab-0.10.3-win-x64.zip)

**⬇ [Скачать K-Lab 0.10.3 для Windows (zip)](https://github.com/gvikiev/K-Lab-Open/releases/download/v0.10.3/K-Lab-0.10.3-win-x64.zip)**

Free beta. Windows 10/11, 64-bit. Nothing else to install.

**What this repository is.** K-Lab-Open holds only the **camera layer** of K-Lab (the libraries that talk to the Pentax K200D and
the camera helper), under the LGPL-3.0. The K-Lab program itself is **free to use but closed source**; it is downloaded from the
Releases here, not built from this repository.

**Что это за репозиторий.** В K-Lab-Open лежит только **слой работы с камерой** (библиотеки для связи с Pentax K200D и помощник
камеры) под лицензией LGPL-3.0. Сама программа K-Lab **бесплатна, но с закрытым исходным кодом**; её скачивают из Releases, а не
собирают из этого репозитория.

---

K-Lab shoots with a **Pentax K200D** connected to your computer by USB: shutter speed, aperture, ISO and exposure
compensation from the screen, Test Shot instead of Live View, Bulb, sequences and intervals, RAW+JPEG straight into a session
folder, and a review of the shots with hints on sharpness, exposure and composition.

![K-Lab Session screen: the camera panel on the right (exposure, ISO, EV, Capture, Test Shot, AF, sequences), the last shot in the middle, its data and the filmstrip](docs/images/k-lab-session.png)

<sub>The Session screen. Right: camera control - shutter, aperture, ISO and EV as the mode dial allows, the Capture, Test and AF
buttons, sequences and intervals. Middle: the last shot with its histogram and exposure hints; below: the session's shots.
Pictured with the built-in camera simulator fed with a real photo. / Экран съёмки: справа — управление камерой, в центре
— последний кадр и его данные, внизу — кадры сессии. Снято со встроенным симулятором камеры на настоящей фотографии.</sub>

## Install in three steps

1. **Download** the zip above, right-click it → Properties → tick **Unblock** → OK, then **Extract All** into a folder such
   as `C:\Tools\K-Lab`.
2. **Camera:** MENU → set-up (wrench) → **USB connection → PC**, then switch the camera off and on, and connect the cable.
3. **Run** `PentaxK200D.App.exe`. If Windows SmartScreen warns: "More info" → "Run anyway". When Windows asks about the
   **K-Lab camera helper**, answer **Yes** - it needs administrator rights only to talk to the camera. The **Session** card in
   the start window unlocks only once the camera answers ("Camera responding"); **Review** works without a camera.

The full step-by-step guide, with common problems and their fixes, is in the archive: `INSTALL-EN.md` (English) and
`INSTALL-RU.md` (Russian).

## Установка в три шага

1. **Скачайте** архив по ссылке выше, правой кнопкой → Свойства → **«Разблокировать»** → ОК, затем **«Извлечь всё…»** в
   папку вроде `C:\Tools\K-Lab`.
2. **Камера:** MENU → настройки (гаечный ключ) → **USB-соединение → PC**, выключите и включите камеру, подключите кабель.
3. **Запустите** `PentaxK200D.App.exe`. Если предупредит SmartScreen: «Подробнее» → «Выполнить в любом случае». Когда Windows
   спросит о **помощнике камеры K-Lab**, ответьте **«Да»** — права администратора нужны ему только для связи с камерой.
   Карточка **«Съёмка»** в стартовом окне открывается, только когда камера ответила («Камера отвечает»); **«Просмотр»** работает
   и без камеры.

Подробная инструкция — в архиве: `INSTALL-RU.md`.

## Good to know

- **Privacy:** the program sends nothing on its own; your photos stay on your computer.
- **Licence:** free for any photography of your own, paid shoots included; pass on only the unmodified zip. The full text is
  `LICENSE.txt` in the zip.
- **Problems or ideas:** [open an issue](https://github.com/gvikiev/K-Lab-Open/issues) and attach the log from
  `%AppData%\PentaxK200D\logs\`.
- **All versions:** [Releases](https://github.com/gvikiev/K-Lab-Open/releases).

---

<sub>This repository also holds the open-source part of K-Lab - the camera libraries and the camera helper (LGPL-3.0). For
developers: [`DEVELOPERS.md`](DEVELOPERS.md).</sub>
