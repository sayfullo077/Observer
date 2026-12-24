# Observer

Informatika sinfi uchun kompyuterlarni boshqarish dasturi (Windows 11, lokal tarmoq).

- `Teacher/` – o'qituvchi paneli (`ObserverTeacher.exe`)
- `Agent/` – o'quvchi kompyuteridagi xizmat (`ObserverAgent.exe`)
- `Common/` – ikkalasi uchun umumiy kod

O'rnatish va foydalanish: [ORNATISH.txt](ORNATISH.txt)

## Yig'ish (build)

.NET SDK 8 kerak. Dastur .NET Framework 4.8 uchun yig'iladi.

```
dotnet build Teacher/Teacher.csproj -c Release
dotnet build Agent/Agent.csproj -c Release
```

`*.key` fayllar maxfiy, ular `.gitignore` orqali repodan chetda qoladi.
