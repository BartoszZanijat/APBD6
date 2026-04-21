# APBD6 – ćwiczenie 6 (ADO.NET)

Projekt: `ClinicAdoNetApi` (ASP.NET Core Web API + kontrolery, bez EF, ADO.NET).

## Przygotowanie bazy

1. Uruchom SQL Server (np. Docker / lokalny SQL Server).
2. Wykonaj skrypt `01_create_and_seed_clinic.sql` (tworzy bazę `ClinicAdoNet` + dane testowe).

## Konfiguracja połączenia

Connection string jest w `ClinicAdoNetApi/appsettings.json` pod kluczem `ConnectionStrings:DefaultConnection`.

## Uruchomienie API

```bash
dotnet run --project .\ClinicAdoNetApi\
```

W trybie Development dostępny jest Swagger UI pod `/swagger`.

## Endpointy

- `GET /api/appointments?status=&patientLastName=`
- `GET /api/appointments/{idAppointment}`
- `POST /api/appointments`
- `PUT /api/appointments/{idAppointment}`
- `DELETE /api/appointments/{idAppointment}`

Przykładowe requesty są w pliku `ClinicAdoNetApi/ClinicAdoNetApi.http`.

