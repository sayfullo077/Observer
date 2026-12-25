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

## O'zgarishlar

- **v1.2.0** — "Kimga: HAMMAGA" ko'rsatkichi; "Hammani boshqarish" (bir oynadan barcha kompyuterlarda bir xil harakat);
  ishlayotgan dasturlar ro'yxati, yopish va taqiqlash; nomi o'zgartirilgan dasturlarni asl nomidan tanish;
  agentni to'xtatishdan himoya (xizmat Stop qabul qilmaydi, jarayon faqat SYSTEM tomonidan yopiladi,
  1 soniyada qayta tiklanish, himoya rejimi: Task Manager/cmd/PowerShell/regedit yopiladi);
  hodisalar plitkada; "ALOQA UZILDI" ogohlantirishi; o'zgarmagan ekran qayta yuborilmaydi.
- **v1.1.2** — bir xil nomli kompyuterlar MAC bo'yicha ajratiladi.
- **v1.1.1** — plitkalar har doim bitta ekranga sig'adi.
- **v1.1.0** — o'z serveringizdan avtomatik yangilanish.
