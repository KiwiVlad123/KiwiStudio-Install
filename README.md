<div align="center">

<img src="src/KiwiStudio/Assets/logo.png" width="100" alt="Логотип KiwiStudio">

# KiwiStudio

**Центр загрузок и установки ZIP-архивов для Windows**

<a href="https://github.com/KiwiVlad123/KiwiStudio-Install/releases/latest"><img src="https://img.shields.io/github/v/release/KiwiVlad123/KiwiStudio-Install?style=for-the-badge&color=805ad5&label=Release" alt="Последний релиз"></a>
<img src="https://img.shields.io/badge/Windows-WPF-5278c7?style=for-the-badge" alt="Windows WPF">
<img src="https://img.shields.io/badge/.NET_Framework-4.8-7954b8?style=for-the-badge" alt=".NET Framework 4.8">

[Скачать EXE](https://github.com/KiwiVlad123/KiwiStudio-Install/releases/latest) · [Возможности](#возможности) · [Сборка](#сборка) · [Архитектура](docs/architecture.md)

<img src="docs/images/preview.png" width="900" alt="Предпросмотр интерфейса KiwiStudio">

*Предпросмотр с демонстрационными данными.*

</div>

## Возможности

- Загрузка файлов по HTTP и HTTPS с выбором пути сохранения.
- Пауза, остановка и продолжение с сохранением частичного файла.
- Прогресс, скорость, оставшееся время и история задач.
- Распаковка ZIP в выбранную папку.
- Просмотр обнаруженных сторонних загрузок.
- Фоновые процессы загрузки могут работать после закрытия окна.

## Установка

1. Откройте [последний релиз](https://github.com/KiwiVlad123/KiwiStudio-Install/releases/latest).
2. Скачайте EXE из раздела **Assets**.
3. Запустите EXE на Windows с .NET Framework 4.8 или новее.

EXE распространяется одним файлом и не имеет цифровой подписи. Продолжение загрузки зависит от поддержки HTTP Range сервером.

## Сборка

Для сборки нужны Windows, PowerShell и .NET Framework с WPF и компилятором C#.

```powershell
.\scripts\build.ps1
.\tests\test-commands.ps1
```

Результат появится в `artifacts/KiwiStudio.exe`. Для работы в Visual Studio откройте [KiwiStudio.sln](KiwiStudio.sln). Сборка из исходников может содержать изменения, ещё не вошедшие в опубликованный релиз.

## Структура

```text
KiwiStudio-Install/
├── src/KiwiStudio/
│   ├── Core/           # Загрузки и распаковка
│   ├── UI/             # Окна, разметка и модели
│   ├── Assets/         # Логотип и графика
│   └── KiwiStudio.csproj
├── scripts/            # Сборка и предпросмотр
├── tests/              # Проверки интерфейса
├── tools/artwork/      # Генератор графики
├── docs/               # Изображения и архитектура
└── KiwiStudio.sln
```

## Безопасность

Адреса загрузок защищены Windows DPAPI для текущего пользователя. Скачивайте файлы из доверенных источников и проверяйте их перед запуском.
