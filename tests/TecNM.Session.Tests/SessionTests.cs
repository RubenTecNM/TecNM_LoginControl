using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using TecNM.Api.Data;
using TecNM.Api.Modules.Session;
using Xunit;

namespace TecNM.Session.Tests;

public sealed class SessionTests
{
    private static IConfiguration Configuration() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Session:FrontendUrl"] = "https://localhost:5173", ["Session:Issuer"] = "issuer",
        ["Session:Audience"] = "audience", ["Session:SigningKey"] = Convert.ToBase64String(new byte[32]),
        ["Session:Microsoft:TenantId"] = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"
    }).Build();

    private static ClaimsPrincipal Principal(params (string Name, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(claim => new Claim(claim.Name, claim.Value))));

    [Fact]
    public async Task FirstLoginBindsVerifiedIdentityAndNeverReplacesIt()
    {
        var connection = Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE")
            ?? throw new InvalidOperationException("Falta SESSION_TEST_DATABASE.");
        var options = new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql(connection).Options;
        await using var db = new TecNMDbContext(options);
        var user = new User { Id = Guid.NewGuid(), UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000004"),
            FirstNames = "Prueba", PaternalLastName = "Prueba", GoogleEmail = "binding@itsmva.edu.mx",
            MicrosoftEmail = "binding@monclova.tecnm.mx" };
        db.Add(user);
        await db.SaveChangesAsync();
        var tenant = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa";
        var oid = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb";
        ClaimsPrincipal Google(string subject, string verified = "true") => Principal(("email", user.GoogleEmail!),
            ("hd", "itsmva.edu.mx"), ("email_verified", verified), ("sub", subject));
        ClaimsPrincipal Microsoft(string objectId, string acct = "0") => Principal(("email", user.MicrosoftEmail!),
            ("acct", acct), ("tid", tenant), ("oid", objectId));
        try
        {
            var service = new SessionService(db, Configuration());
            Assert.Null(await service.FindAuthorizedUserAsync("google", Google("unverified", "false"), default));
            Assert.Null(await service.FindAuthorizedUserAsync("microsoft", Principal(("email", user.MicrosoftEmail!),
                ("tid", "cccccccc-cccc-4ccc-8ccc-cccccccccccc"), ("oid", oid)), default));
            Assert.NotNull(await service.FindAuthorizedUserAsync("google", Google("bound-id"), default));
            Assert.NotNull(await service.FindAuthorizedUserAsync("microsoft", Principal(("email", user.MicrosoftEmail!), ("tid", tenant), ("oid", oid)), default));
            Assert.NotNull(await service.FindAuthorizedUserAsync("microsoft", Microsoft(oid, "1"), default));
            Assert.Null(await service.FindAuthorizedUserAsync("microsoft", Principal(("email", "no-registrado@monclova.tecnm.mx"), ("tid", tenant), ("oid", oid)), default));
            Assert.Null(await service.FindAuthorizedUserAsync("google", Google("replacement"), default));
            Assert.Null(await service.FindAuthorizedUserAsync("microsoft", Microsoft("cccccccc-cccc-4ccc-8ccc-cccccccccccc"), default));
            var saved = await db.Set<User>().AsNoTracking().SingleAsync(item => item.Id == user.Id);
            Assert.Equal("bound-id", saved.GoogleSubject);
            Assert.Equal(Guid.Parse(tenant), saved.MicrosoftTenantId);
            Assert.Equal(Guid.Parse(oid), saved.MicrosoftObjectId);

            var other = new User { Id = Guid.NewGuid(), UserTypeId = user.UserTypeId, FirstNames = "Otra",
                PaternalLastName = "Persona", GoogleEmail = "otherbinding@itsmva.edu.mx",
                MicrosoftEmail = "otherbinding@monclova.tecnm.mx" };
            db.Add(other);
            await db.SaveChangesAsync();
            try
            {
                var reused = Principal(("email", other.GoogleEmail!), ("hd", "itsmva.edu.mx"),
                    ("email_verified", "true"), ("sub", "bound-id"));
                Assert.Null(await service.FindAuthorizedUserAsync("google", reused, default));
                var reusedMicrosoft = Principal(("email", other.MicrosoftEmail!), ("acct", "0"), ("tid", tenant), ("oid", oid));
                Assert.Null(await service.FindAuthorizedUserAsync("microsoft", reusedMicrosoft, default));
            }
            finally { db.Remove(other); await db.SaveChangesAsync(); }
        }
        finally { db.Remove(user); await db.SaveChangesAsync(); }
    }

    [Fact]
    public async Task ConcurrentFirstLoginsBindOnlyOneIdentity()
    {
        var connection = Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE")
            ?? throw new InvalidOperationException("Falta SESSION_TEST_DATABASE.");
        var options = new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql(connection).Options;
        await using var db = new TecNMDbContext(options);
        var user = new User { Id = Guid.NewGuid(), UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000004"),
            FirstNames = "Prueba", PaternalLastName = "Concurrente", GoogleEmail = "race@itsmva.edu.mx" };
        db.Add(user);
        await db.SaveChangesAsync();
        async Task<User?> Login(string subject)
        {
            await using var context = new TecNMDbContext(options);
            return await new SessionService(context, Configuration()).FindAuthorizedUserAsync("google",
                Principal(("email", user.GoogleEmail!), ("email_verified", "true"), ("hd", "itsmva.edu.mx"), ("sub", subject)), default);
        }
        try
        {
            var results = await Task.WhenAll(Login("race-one"), Login("race-two"));
            Assert.Single(results, result => result is not null);
        }
        finally { db.Remove(user); await db.SaveChangesAsync(); }
    }

    [Fact]
    public async Task UnregisteredInstitutionalAccountsAreClassifiedByEnrollment()
    {
        var connection = Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE")
            ?? throw new InvalidOperationException("Falta SESSION_TEST_DATABASE.");
        var options = new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql(connection).Options;
        await using var db = new TecNMDbContext(options);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var googleEmail = $"nueva-{suffix}@itsmva.edu.mx";
        var microsoftEmail = $"nuevo-{suffix}@monclova.tecnm.mx";
        var googleEnrollment = $"i{Random.Shared.Next(10000000, 100000000)}";
        var microsoftEnrollment = $"ab{Random.Shared.Next(10000000, 100000000)}";
        var studentGoogleEmail = $"{googleEnrollment}@itsmva.edu.mx";
        var studentMicrosoftEmail = $"{microsoftEnrollment}@monclova.tecnm.mx";
        var tenant = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        var objectId = Guid.NewGuid();
        var studentObjectId = Guid.NewGuid();
        try
        {
            var service = new SessionService(db, Configuration());
            var google = await service.FindAuthorizedUserAsync("google", Principal(
                ("email", googleEmail), ("email_verified", "true"), ("hd", "itsmva.edu.mx"),
                ("sub", $"google-{suffix}"), ("given_name", "Ana"), ("family_name", "García")), default);
            Assert.NotNull(google);
            Assert.Equal("docente", google!.UserType.Code);
            Assert.Equal("Ana", google.FirstNames);
            Assert.Equal("García", google.PaternalLastName);
            Assert.Equal(googleEmail, google.GoogleEmail);
            Assert.Equal($"google-{suffix}", google.GoogleSubject);
            Assert.False(await db.Set<Student>().AnyAsync(student => student.UserId == google.Id));

            var microsoft = await service.FindAuthorizedUserAsync("microsoft", Principal(
                ("email", microsoftEmail), ("tid", tenant.ToString()), ("oid", objectId.ToString()),
                ("name", "Luis Pérez López")), default);
            Assert.NotNull(microsoft);
            Assert.Equal("docente", microsoft!.UserType.Code);
            Assert.Equal("Luis", microsoft.FirstNames);
            Assert.Equal("Pérez López", microsoft.PaternalLastName);
            Assert.Equal(microsoftEmail, microsoft.MicrosoftEmail);
            Assert.Equal(tenant, microsoft.MicrosoftTenantId);
            Assert.Equal(objectId, microsoft.MicrosoftObjectId);
            Assert.False(await db.Set<Student>().AnyAsync(student => student.UserId == microsoft.Id));

            var studentGoogle = await service.FindAuthorizedUserAsync("google", Principal(
                ("email", studentGoogleEmail), ("email_verified", "true"), ("hd", "itsmva.edu.mx"),
                ("sub", $"google-stu-{suffix}"), ("given_name", "Sofía"), ("family_name", "Ruiz")), default);
            Assert.NotNull(studentGoogle);
            Assert.Equal("default", studentGoogle!.UserType.Code);
            var studentGoogleRow = await db.Set<Student>().AsNoTracking().SingleOrDefaultAsync(student => student.UserId == studentGoogle.Id);
            Assert.NotNull(studentGoogleRow);
            Assert.Equal(googleEnrollment, studentGoogleRow!.EnrollmentNumber);
            Assert.Null(studentGoogleRow.CareerId);
            Assert.Null(studentGoogleRow.Semester);

            var studentMicrosoft = await service.FindAuthorizedUserAsync("microsoft", Principal(
                ("email", studentMicrosoftEmail), ("tid", tenant.ToString()), ("oid", studentObjectId.ToString()),
                ("name", "Diego Morales")), default);
            Assert.NotNull(studentMicrosoft);
            Assert.Equal("default", studentMicrosoft!.UserType.Code);
            var studentMicrosoftRow = await db.Set<Student>().AsNoTracking().SingleOrDefaultAsync(student => student.UserId == studentMicrosoft.Id);
            Assert.NotNull(studentMicrosoftRow);
            Assert.Equal(microsoftEnrollment, studentMicrosoftRow!.EnrollmentNumber);
            Assert.Null(studentMicrosoftRow.CareerId);
            Assert.Null(studentMicrosoftRow.Semester);

            Assert.Null(await service.FindAuthorizedUserAsync("google", Principal(
                ("email", $"ajena-{suffix}@example.com"), ("email_verified", "true"), ("hd", "itsmva.edu.mx"),
                ("sub", $"ajeno-{suffix}")), default));
            Assert.Null(await service.FindAuthorizedUserAsync("microsoft", Principal(
                ("email", $"ajena-{suffix}@monclova.tecnm.mx"), ("tid", Guid.NewGuid().ToString()),
                ("oid", Guid.NewGuid().ToString())), default));
            Assert.False(await db.Set<User>().AnyAsync(user => user.GoogleEmail == $"ajena-{suffix}@example.com"));
        }
        finally
        {
            foreach (var user in await db.Set<User>().Where(user =>
                user.GoogleEmail == googleEmail
                || user.MicrosoftEmail == microsoftEmail
                || user.GoogleEmail == studentGoogleEmail
                || user.MicrosoftEmail == studentMicrosoftEmail).ToListAsync())
            {
                db.Remove(user);
            }
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task ExistingDefaultUsersAreClassifiedOnLoginAndStudentsAreIdempotent()
    {
        var connection = Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE")
            ?? throw new InvalidOperationException("Falta SESSION_TEST_DATABASE.");
        var options = new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql(connection).Options;
        await using var db = new TecNMDbContext(options);
        var defaultTypeId = Guid.Parse("00000000-0000-4000-8000-000000000004");
        var adminTypeId = Guid.Parse("00000000-0000-4000-8000-000000000002");
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var studentEnrollment = $"c{Random.Shared.Next(10000000, 100000000)}";
        var existingStudentUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Alumno",
            PaternalLastName = "Existente",
            GoogleEmail = $"{studentEnrollment}@itsmva.edu.mx"
        };
        var existingTeacherUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Docente",
            PaternalLastName = "Existente",
            GoogleEmail = $"docente-previo-{suffix}@itsmva.edu.mx"
        };
        var existingAdminUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = adminTypeId,
            FirstNames = "Admin",
            PaternalLastName = "Existente",
            GoogleEmail = $"z{Random.Shared.Next(10000000, 100000000)}@itsmva.edu.mx"
        };
        db.AddRange(existingStudentUser, existingTeacherUser, existingAdminUser);
        await db.SaveChangesAsync();

        try
        {
            var service = new SessionService(db, Configuration());
            ClaimsPrincipal GoogleClaim(string email, string subject) => Principal(
                ("email", email), ("email_verified", "true"), ("hd", "itsmva.edu.mx"), ("sub", subject));

            var firstStudentLogin = await service.FindAuthorizedUserAsync("google",
                GoogleClaim(existingStudentUser.GoogleEmail!, $"sub-stu-{suffix}"), default);
            Assert.NotNull(firstStudentLogin);
            Assert.Equal("default", firstStudentLogin!.UserType.Code);
            var studentRow = await db.Set<Student>().SingleOrDefaultAsync(s => s.UserId == existingStudentUser.Id);
            Assert.NotNull(studentRow);
            Assert.Equal(studentEnrollment, studentRow!.EnrollmentNumber);
            Assert.Null(studentRow.CareerId);
            Assert.Null(studentRow.Semester);

            var industrialCareerId = Guid.Parse("00000000-0000-4000-8000-000000000102");
            studentRow.CareerId = industrialCareerId;
            studentRow.Semester = 4;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var secondStudentLogin = await service.FindAuthorizedUserAsync("google",
                GoogleClaim(existingStudentUser.GoogleEmail!, $"sub-stu-{suffix}"), default);
            Assert.NotNull(secondStudentLogin);
            Assert.Equal("default", secondStudentLogin!.UserType.Code);
            var studentsCount = await db.Set<Student>().CountAsync(s => s.UserId == existingStudentUser.Id);
            Assert.Equal(1, studentsCount);
            var persistedStudent = await db.Set<Student>().AsNoTracking().SingleAsync(s => s.UserId == existingStudentUser.Id);
            Assert.Equal(industrialCareerId, persistedStudent.CareerId);
            Assert.Equal(4, persistedStudent.Semester);

            var teacherLogin = await service.FindAuthorizedUserAsync("google",
                GoogleClaim(existingTeacherUser.GoogleEmail!, $"sub-doc-{suffix}"), default);
            Assert.NotNull(teacherLogin);
            Assert.Equal("docente", teacherLogin!.UserType.Code);
            Assert.False(await db.Set<Student>().AnyAsync(s => s.UserId == existingTeacherUser.Id));

            var savedTeacher = await db.Set<User>().Include(u => u.UserType).AsNoTracking()
                .SingleAsync(u => u.Id == existingTeacherUser.Id);
            Assert.Equal("docente", savedTeacher.UserType.Code);

            var token = service.CreateToken(teacherLogin, out _);
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
            Assert.Equal("docente", jwt.Payload["user_type"]);
            var session = await service.GetSessionAsync(token, default);
            Assert.NotNull(session);
            Assert.Equal("docente", session!.User.UserType.Code);

            var adminLogin = await service.FindAuthorizedUserAsync("google",
                GoogleClaim(existingAdminUser.GoogleEmail!, $"sub-adm-{suffix}"), default);
            Assert.NotNull(adminLogin);
            Assert.Equal("admin", adminLogin!.UserType.Code);
            Assert.False(await db.Set<Student>().AnyAsync(s => s.UserId == existingAdminUser.Id));
        }
        finally
        {
            db.ChangeTracker.Clear();
            foreach (var id in new[] { existingStudentUser.Id, existingTeacherUser.Id, existingAdminUser.Id })
            {
                var found = await db.Set<User>().SingleOrDefaultAsync(u => u.Id == id);
                if (found is not null) db.Remove(found);
            }
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task EnrollmentUnificationLinksProvidersAndRejectsConflicts()
    {
        var connection = Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE")
            ?? throw new InvalidOperationException("Falta SESSION_TEST_DATABASE.");
        var options = new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql(connection).Options;
        await using var db = new TecNMDbContext(options);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");

        var msFirstEnrollment = $"m{Random.Shared.Next(10000000, 100000000)}";
        var gFirstEnrollment = $"g{Random.Shared.Next(10000000, 100000000)}";
        var conflictOppositeEnrollment = $"x{Random.Shared.Next(10000000, 100000000)}";
        var conflictGoogleOppositeEnrollment = $"w{Random.Shared.Next(10000000, 100000000)}";
        var conflictSubEnrollment = $"y{Random.Shared.Next(10000000, 100000000)}";
        var conflictOidEnrollment = $"v{Random.Shared.Next(10000000, 100000000)}";
        var concurrentEnrollment = $"k{Random.Shared.Next(10000000, 100000000)}";

        var msFirstOid = Guid.NewGuid();
        var gFirstOid = Guid.NewGuid();
        var conflictMsOid = Guid.NewGuid();
        var existingOwnerOid = Guid.NewGuid();

        var defaultTypeId = Guid.Parse("00000000-0000-4000-8000-000000000004");
        var conflictUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Conflicto",
            PaternalLastName = "Proveedor",
            MicrosoftEmail = $"{conflictOppositeEnrollment}@monclova.tecnm.mx",
            MicrosoftTenantId = tenant,
            MicrosoftObjectId = conflictMsOid,
            GoogleEmail = $"otro-{suffix}@itsmva.edu.mx",
            GoogleSubject = $"otro-sub-{suffix}"
        };
        var conflictGoogleUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Conflicto",
            PaternalLastName = "Microsoft",
            GoogleEmail = $"{conflictGoogleOppositeEnrollment}@itsmva.edu.mx",
            GoogleSubject = $"c-g-sub-{suffix}",
            MicrosoftEmail = $"otra-ms-{suffix}@monclova.tecnm.mx",
            MicrosoftTenantId = tenant,
            MicrosoftObjectId = Guid.NewGuid()
        };
        var targetForIdConflict = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Objetivo",
            PaternalLastName = "Libre",
            MicrosoftEmail = $"{conflictSubEnrollment}@monclova.tecnm.mx",
            MicrosoftTenantId = tenant,
            MicrosoftObjectId = Guid.NewGuid()
        };
        var targetForMsIdConflict = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Objetivo",
            PaternalLastName = "Microsoft",
            GoogleEmail = $"{conflictOidEnrollment}@itsmva.edu.mx",
            GoogleSubject = $"obj-g-sub-{suffix}"
        };
        var ownerOfGoogleSub = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = defaultTypeId,
            FirstNames = "Dueño",
            PaternalLastName = "Subject",
            GoogleEmail = $"dueno-sub-{suffix}@itsmva.edu.mx",
            GoogleSubject = $"taken-sub-{suffix}",
            MicrosoftEmail = $"dueno-oid-{suffix}@monclova.tecnm.mx",
            MicrosoftTenantId = tenant,
            MicrosoftObjectId = existingOwnerOid
        };
        db.AddRange(conflictUser, conflictGoogleUser, targetForIdConflict, targetForMsIdConflict, ownerOfGoogleSub);
        await db.SaveChangesAsync();

        try
        {
            var service = new SessionService(db, Configuration());

            // 1. Microsoft first -> Google second
            var msUser = await service.FindAuthorizedUserAsync("microsoft", Principal(
                ("email", $"{msFirstEnrollment}@monclova.tecnm.mx"),
                ("tid", tenant.ToString()), ("oid", msFirstOid.ToString()),
                ("name", "Mario Vega")), default);
            Assert.NotNull(msUser);
            Assert.Equal("default", msUser!.UserType.Code);

            var gAfterMs = await service.FindAuthorizedUserAsync("google", Principal(
                ("email", $"  {msFirstEnrollment.ToUpperInvariant()}@itsmva.edu.mx "),
                ("email_verified", "true"), ("hd", "itsmva.edu.mx"),
                ("sub", $"ms-then-g-{suffix}")), default);
            Assert.NotNull(gAfterMs);
            Assert.Equal(msUser.Id, gAfterMs!.Id);
            Assert.Equal($"{msFirstEnrollment}@itsmva.edu.mx", gAfterMs.GoogleEmail);
            Assert.Equal($"ms-then-g-{suffix}", gAfterMs.GoogleSubject);
            Assert.Equal($"{msFirstEnrollment}@monclova.tecnm.mx", gAfterMs.MicrosoftEmail);
            Assert.Equal(tenant, gAfterMs.MicrosoftTenantId);
            Assert.Equal(msFirstOid, gAfterMs.MicrosoftObjectId);
            Assert.Equal(1, await db.Set<Student>().CountAsync(s => s.UserId == msUser.Id));

            // 2. Google first -> Microsoft second
            var gUser = await service.FindAuthorizedUserAsync("google", Principal(
                ("email", $"{gFirstEnrollment}@itsmva.edu.mx"),
                ("email_verified", "true"), ("hd", "itsmva.edu.mx"),
                ("sub", $"g-then-ms-{suffix}"), ("given_name", "Laura"), ("family_name", "Núñez")), default);
            Assert.NotNull(gUser);
            Assert.Equal("default", gUser!.UserType.Code);

            var msAfterG = await service.FindAuthorizedUserAsync("microsoft", Principal(
                ("email", $"{gFirstEnrollment.ToUpperInvariant()}@monclova.tecnm.mx"),
                ("tid", tenant.ToString()), ("oid", gFirstOid.ToString())), default);
            Assert.NotNull(msAfterG);
            Assert.Equal(gUser.Id, msAfterG!.Id);
            Assert.Equal($"{gFirstEnrollment}@itsmva.edu.mx", msAfterG.GoogleEmail);
            Assert.Equal($"g-then-ms-{suffix}", msAfterG.GoogleSubject);
            Assert.Equal($"{gFirstEnrollment}@monclova.tecnm.mx", msAfterG.MicrosoftEmail);
            Assert.Equal(tenant, msAfterG.MicrosoftTenantId);
            Assert.Equal(gFirstOid, msAfterG.MicrosoftObjectId);
            Assert.Equal(1, await db.Set<Student>().CountAsync(s => s.UserId == gUser.Id));

            // 3. Conflict: opposite user already has another email/identity on the incoming provider
            Assert.Null(await service.FindAuthorizedUserAsync("google", Principal(
                ("email", $"{conflictOppositeEnrollment}@itsmva.edu.mx"),
                ("email_verified", "true"), ("hd", "itsmva.edu.mx"),
                ("sub", $"new-conflict-sub-{suffix}")), default));
            Assert.False(await db.Set<User>().AnyAsync(u => u.GoogleEmail == $"{conflictOppositeEnrollment}@itsmva.edu.mx"));

            Assert.Null(await service.FindAuthorizedUserAsync("microsoft", Principal(
                ("email", $"{conflictGoogleOppositeEnrollment}@monclova.tecnm.mx"),
                ("tid", tenant.ToString()), ("oid", Guid.NewGuid().ToString())), default));
            Assert.False(await db.Set<User>().AnyAsync(u => u.MicrosoftEmail == $"{conflictGoogleOppositeEnrollment}@monclova.tecnm.mx"));

            // Conflict: incoming external identifier already belongs to another user
            Assert.Null(await service.FindAuthorizedUserAsync("google", Principal(
                ("email", $"{conflictSubEnrollment}@itsmva.edu.mx"),
                ("email_verified", "true"), ("hd", "itsmva.edu.mx"),
                ("sub", ownerOfGoogleSub.GoogleSubject!)), default));
            var unlinkedTarget = await db.Set<User>().AsNoTracking().SingleAsync(u => u.Id == targetForIdConflict.Id);
            Assert.Null(unlinkedTarget.GoogleEmail);
            Assert.Null(unlinkedTarget.GoogleSubject);
            Assert.False(await db.Set<User>().AnyAsync(u => u.GoogleEmail == $"{conflictSubEnrollment}@itsmva.edu.mx"));

            Assert.Null(await service.FindAuthorizedUserAsync("microsoft", Principal(
                ("email", $"{conflictOidEnrollment}@monclova.tecnm.mx"),
                ("tid", tenant.ToString()), ("oid", existingOwnerOid.ToString())), default));
            var unlinkedMsTarget = await db.Set<User>().AsNoTracking().SingleAsync(u => u.Id == targetForMsIdConflict.Id);
            Assert.Null(unlinkedMsTarget.MicrosoftEmail);
            Assert.Null(unlinkedMsTarget.MicrosoftTenantId);
            Assert.Null(unlinkedMsTarget.MicrosoftObjectId);
            Assert.False(await db.Set<User>().AnyAsync(u => u.MicrosoftEmail == $"{conflictOidEnrollment}@monclova.tecnm.mx"));

            // 4. Concurrent first logins with same enrollment create one user and one student row
            async Task<User?> ConcurrentStudentLogin()
            {
                await using var context = new TecNMDbContext(options);
                return await new SessionService(context, Configuration()).FindAuthorizedUserAsync("google", Principal(
                    ("email", $"{concurrentEnrollment}@itsmva.edu.mx"),
                    ("email_verified", "true"), ("hd", "itsmva.edu.mx"),
                    ("sub", $"concurrent-stu-{suffix}")), default);
            }
            var concurrentResults = await Task.WhenAll(ConcurrentStudentLogin(), ConcurrentStudentLogin());
            Assert.All(concurrentResults, result => Assert.NotNull(result));
            Assert.Equal(1, await db.Set<User>().CountAsync(u => u.GoogleEmail == $"{concurrentEnrollment}@itsmva.edu.mx"));
            Assert.Equal(1, await db.Set<Student>().CountAsync(s => s.EnrollmentNumber == concurrentEnrollment));
        }
        finally
        {
            db.ChangeTracker.Clear();
            var cleanupEmails = new[]
            {
                $"{msFirstEnrollment}@monclova.tecnm.mx",
                $"{gFirstEnrollment}@itsmva.edu.mx",
                $"{concurrentEnrollment}@itsmva.edu.mx",
                conflictUser.MicrosoftEmail,
                conflictGoogleUser.GoogleEmail,
                targetForIdConflict.MicrosoftEmail,
                targetForMsIdConflict.GoogleEmail,
                ownerOfGoogleSub.GoogleEmail
            };
            foreach (var user in await db.Set<User>().Where(u =>
                (u.GoogleEmail != null && cleanupEmails.Contains(u.GoogleEmail))
                || (u.MicrosoftEmail != null && cleanupEmails.Contains(u.MicrosoftEmail))).ToListAsync())
            {
                db.Remove(user);
            }
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task ConcurrentAutoProvisioningCreatesOnlyOneIdentity()
    {
        var connection = Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE")
            ?? throw new InvalidOperationException("Falta SESSION_TEST_DATABASE.");
        var options = new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql(connection).Options;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"carrera-{suffix}@itsmva.edu.mx";
        var otherEmail = $"carrera-{suffix}-b@itsmva.edu.mx";
        async Task<User?> Login(string address, string subject)
        {
            await using var context = new TecNMDbContext(options);
            return await new SessionService(context, Configuration()).FindAuthorizedUserAsync("google",
                Principal(("email", address), ("email_verified", "true"), ("hd", "itsmva.edu.mx"), ("sub", subject)), default);
        }
        try
        {
            var same = await Task.WhenAll(Login(email, $"carrera-{suffix}"), Login(email, $"carrera-{suffix}"));
            Assert.All(same, user => Assert.NotNull(user));
            await using (var check = new TecNMDbContext(options))
                Assert.Equal(1, await check.Set<User>().CountAsync(user => user.GoogleEmail == email));

            var different = await Task.WhenAll(Login(otherEmail, $"otro-{suffix}-1"), Login(otherEmail, $"otro-{suffix}-2"));
            Assert.Single(different, user => user is not null);
            await using (var check = new TecNMDbContext(options))
                Assert.Equal(1, await check.Set<User>().CountAsync(user => user.GoogleEmail == otherEmail));
        }
        finally
        {
            await using var cleanup = new TecNMDbContext(options);
            foreach (var user in await cleanup.Set<User>().Where(user => user.GoogleEmail == email || user.GoogleEmail == otherEmail).ToListAsync())
                cleanup.Remove(user);
            await cleanup.SaveChangesAsync();
        }
    }

    [Fact]
    public void CsrfRequiresExactTrustedOrigin()
    {
        using var db = new TecNMDbContext(new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql("Host=localhost;Database=unused").Options);
        var service = new SessionService(db, Configuration());
        Assert.True(service.IsTrustedOrigin("https://localhost:5173"));
        Assert.False(service.IsTrustedOrigin("https://localhost:5174"));
        Assert.False(service.IsTrustedOrigin("https://localhost:5173.evil.example"));
        Assert.False(service.IsTrustedOrigin(null));
    }

    [Fact]
    public async Task RegisteredIdentityAndSessionAreValidatedAgainstDatabase()
    {
        var connection = Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE")
            ?? throw new InvalidOperationException("SESSION_TEST_DATABASE debe apuntar a una base aislada inicializada con database.sql.");
        await using var db = new TecNMDbContext(new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql(connection).Options);
        var user = new User
        {
            Id = Guid.NewGuid(), UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000003"),
            FirstNames = "Ana", PaternalLastName = "García", GoogleEmail = "ana@itsmva.edu.mx", GoogleSubject = "google-id",
            MicrosoftEmail = "ana@monclova.tecnm.mx", MicrosoftTenantId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"),
            MicrosoftObjectId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb")
        };
        db.Add(user);
        await db.SaveChangesAsync();
        var service = new SessionService(db, Configuration());
        try
        {
            var google = Principal(("email", " ANA@itsmva.edu.mx "), ("email_verified", "true"), ("hd", "itsmva.edu.mx"), ("sub", "google-id"));
            var microsoft = Principal(("email", "ana@monclova.tecnm.mx"), ("acct", "0"), ("tid", user.MicrosoftTenantId!.Value.ToString()), ("oid", user.MicrosoftObjectId!.Value.ToString()));
            var authorized = await service.FindAuthorizedUserAsync("google", google, default);
            Assert.NotNull(authorized);
            Assert.NotNull(await service.FindAuthorizedUserAsync("microsoft", microsoft, default));
            Assert.Null(await service.FindAuthorizedUserAsync("google", Principal(("email", "ana@itsmva.edu.mx"), ("email_verified", "true"), ("hd", "itsmva.edu.mx"), ("sub", "wrong")), default));
            Assert.Null(await service.FindAuthorizedUserAsync("google", Principal(("email", "ana@sub.itsmva.edu.mx"), ("email_verified", "true"), ("hd", "itsmva.edu.mx"), ("sub", "google-id")), default));
            Assert.NotNull(await service.FindAuthorizedUserAsync("microsoft", Principal(("email", "ana@monclova.tecnm.mx"), ("acct", "1"), ("tid", user.MicrosoftTenantId.Value.ToString()), ("oid", user.MicrosoftObjectId.Value.ToString())), default));
            Assert.NotNull(await service.FindAuthorizedUserAsync("microsoft", Principal(("email", "ana@monclova.tecnm.mx"), ("tid", user.MicrosoftTenantId.Value.ToString()), ("oid", user.MicrosoftObjectId.Value.ToString())), default));

            var token = service.CreateToken(authorized!, out var expires);
            var parsed = new JwtSecurityTokenHandler().ReadJwtToken(token);
            Assert.Equal(new[] { "aud", "exp", "iat", "iss", "jti", "sub", "user_type" }, parsed.Payload.Keys.Order().ToArray());
            Assert.Equal("docente", parsed.Payload["user_type"]);
            Assert.Equal(TimeSpan.FromHours(1), expires - DateTimeOffset.FromUnixTimeSeconds((long)parsed.Payload["iat"]));
            Assert.NotNull(await service.GetSessionAsync(token, default));
            Assert.Null(await service.GetSessionAsync(token + "x", default));
            var key = new SymmetricSecurityKey(new byte[32]);
            string Sign(string issuer, string audience, DateTime expiry) => new JwtSecurityTokenHandler().WriteToken(
                new JwtSecurityToken(issuer, audience, [new Claim("sub", user.Id.ToString())], expires: expiry,
                    signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256)));
            Assert.Null(await service.GetSessionAsync(Sign("issuer", "audience", DateTime.UtcNow.AddMinutes(-1)), default));
            Assert.Null(await service.GetSessionAsync(Sign("other-issuer", "audience", DateTime.UtcNow.AddMinutes(1)), default));
            Assert.Null(await service.GetSessionAsync(Sign("issuer", "other-audience", DateTime.UtcNow.AddMinutes(1)), default));
            user.UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000002");
            await db.SaveChangesAsync();
            Assert.Equal("admin", (await service.GetSessionAsync(token, default))!.User.UserType.Code);
            var session = await service.GetSessionAsync(token, default);
            await service.RevokeAsync(session!, default);
            Assert.Null(await service.GetSessionAsync(token, default));
            db.Remove(user);
            await db.SaveChangesAsync();
            Assert.Null(await service.GetSessionAsync(token, default));
        }
        finally
        {
            if (await db.Set<User>().AnyAsync(item => item.Id == user.Id)) { db.Remove(user); await db.SaveChangesAsync(); }
        }
    }

    [Fact]
    public async Task StudentProfile_ExposedInSession_AndUpdatedWithValidation()
    {
        var connection = Environment.GetEnvironmentVariable("SESSION_TEST_DATABASE")
            ?? throw new InvalidOperationException("Falta SESSION_TEST_DATABASE.");
        var options = new DbContextOptionsBuilder<TecNMDbContext>().UseNpgsql(connection).Options;
        await using var db = new TecNMDbContext(options);
        var service = new SessionService(db, Configuration());
        var studentUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000004"),
            FirstNames = "Alumno",
            PaternalLastName = "Prueba",
            MicrosoftEmail = "i21059999@monclova.tecnm.mx"
        };
        var docenteUser = new User
        {
            Id = Guid.NewGuid(),
            UserTypeId = Guid.Parse("00000000-0000-4000-8000-000000000003"),
            FirstNames = "Docente",
            PaternalLastName = "Prueba",
            MicrosoftEmail = "docente.perfil@monclova.tecnm.mx"
        };
        db.AddRange(studentUser, docenteUser);
        db.Add(new Student { UserId = studentUser.Id, EnrollmentNumber = "i21059999", CareerId = null, Semester = null });
        await db.SaveChangesAsync();
        try
        {
            studentUser.UserType = await db.Set<UserType>().SingleAsync(t => t.Id == studentUser.UserTypeId);
            docenteUser.UserType = await db.Set<UserType>().SingleAsync(t => t.Id == docenteUser.UserTypeId);

            var studentToken = service.CreateToken(studentUser, out _);
            var docenteToken = service.CreateToken(docenteUser, out _);

            var careers = await service.GetCareersAsync(default);
            Assert.Equal(7, careers.Count);
            Assert.Equal(careers.OrderBy(c => c.Name).Select(c => c.Name), careers.Select(c => c.Name));

            var initialSession = await service.GetSessionAsync(studentToken, default);
            Assert.NotNull(initialSession?.User.Student);
            Assert.Equal("i21059999", initialSession!.User.Student!.EnrollmentNumber);
            Assert.Null(initialSession.User.Student.CareerId);
            Assert.Null(initialSession.User.Student.CareerName);
            Assert.Null(initialSession.User.Student.Semester);

            var docenteSession = await service.GetSessionAsync(docenteToken, default);
            Assert.NotNull(docenteSession);
            Assert.Null(docenteSession!.User.Student);

            var informaticaId = Guid.Parse("00000000-0000-4000-8000-000000000101");
            var energiasId = Guid.Parse("00000000-0000-4000-8000-000000000105");

            var nullCareer = await service.UpdateStudentProfileAsync(studentUser.Id, null, 5, default);
            Assert.Equal(StudentProfileUpdateStatus.Invalid, nullCareer.Status);

            var emptyCareer = await service.UpdateStudentProfileAsync(studentUser.Id, Guid.Empty, 5, default);
            Assert.Equal(StudentProfileUpdateStatus.Invalid, emptyCareer.Status);

            var unknownCareer = await service.UpdateStudentProfileAsync(studentUser.Id, Guid.Parse("00000000-0000-4000-8000-000000000999"), 5, default);
            Assert.Equal(StudentProfileUpdateStatus.Invalid, unknownCareer.Status);

            var invalidSemesterLow = await service.UpdateStudentProfileAsync(studentUser.Id, informaticaId, 0, default);
            Assert.Equal(StudentProfileUpdateStatus.Invalid, invalidSemesterLow.Status);

            var invalidSemesterHigh = await service.UpdateStudentProfileAsync(studentUser.Id, informaticaId, 15, default);
            Assert.Equal(StudentProfileUpdateStatus.Invalid, invalidSemesterHigh.Status);

            var notFound = await service.UpdateStudentProfileAsync(docenteUser.Id, informaticaId, 5, default);
            Assert.Equal(StudentProfileUpdateStatus.NotFound, notFound.Status);

            var updated = await service.UpdateStudentProfileAsync(studentUser.Id, energiasId, 7, default);
            Assert.Equal(StudentProfileUpdateStatus.Updated, updated.Status);
            Assert.Equal("i21059999", updated.Student!.EnrollmentNumber);
            Assert.Equal(energiasId, updated.Student.CareerId);
            Assert.Equal("Ingeniería en Energías Sustentables", updated.Student.CareerName);
            Assert.Equal(7, updated.Student.Semester);

            var refreshedSession = await service.GetSessionAsync(studentToken, default);
            Assert.Equal(energiasId, refreshedSession!.User.Student!.CareerId);
            Assert.Equal("Ingeniería en Energías Sustentables", refreshedSession.User.Student.CareerName);
            Assert.Equal(7, refreshedSession.User.Student.Semester);

            // HTTP controller check for GET /api/session/careers and PUT /api/session/student
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Session:FrontendUrl"] = "https://localhost:5173",
                ["Session:Issuer"] = "issuer",
                ["Session:Audience"] = "audience",
                ["Session:SigningKey"] = Convert.ToBase64String(new byte[32])
            });
            builder.Services.AddControllers().AddApplicationPart(typeof(SessionController).Assembly);
            builder.Services.AddScoped<SessionService>();
            builder.Services.AddDbContext<TecNMDbContext>(o => o.UseNpgsql(connection));
            await using var app = builder.Build();
            app.Urls.Add("http://127.0.0.1:0");
            app.MapControllers();
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

            using (var unauthResp = await client.GetAsync("/api/session/careers"))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);
            }

            using (var careersReq = new HttpRequestMessage(HttpMethod.Get, "/api/session/careers"))
            {
                careersReq.Headers.Add("Cookie", $"{SessionService.CookieName}={studentToken}");
                using var careersResp = await client.SendAsync(careersReq);
                Assert.Equal(HttpStatusCode.OK, careersResp.StatusCode);
                using var doc = JsonDocument.Parse(await careersResp.Content.ReadAsStringAsync());
                var items = doc.RootElement.EnumerateArray().ToList();
                Assert.Equal(7, items.Count);
                Assert.Contains(items, c => c.GetProperty("id").GetGuid() == informaticaId && c.GetProperty("name").GetString() == "Ingeniería Informática");
            }

            var mecatronicaId = Guid.Parse("00000000-0000-4000-8000-000000000106");
            using (var putReq = new HttpRequestMessage(HttpMethod.Put, "/api/session/student"))
            {
                putReq.Headers.Add("Origin", "https://localhost:5173");
                putReq.Headers.Add("Cookie", $"{SessionService.CookieName}={studentToken}");
                putReq.Content = JsonContent.Create(new { careerId = mecatronicaId, semester = 9 });
                using var putResp = await client.SendAsync(putReq);
                Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
                using var doc = JsonDocument.Parse(await putResp.Content.ReadAsStringAsync());
                Assert.Equal(mecatronicaId, doc.RootElement.GetProperty("careerId").GetGuid());
                Assert.Equal("Ingeniería Mecatrónica", doc.RootElement.GetProperty("careerName").GetString());
                Assert.Equal(9, doc.RootElement.GetProperty("semester").GetInt32());
            }
        }
        finally
        {
            if (await db.Set<User>().AnyAsync(item => item.Id == studentUser.Id)) db.Remove(studentUser);
            if (await db.Set<User>().AnyAsync(item => item.Id == docenteUser.Id)) db.Remove(docenteUser);
            await db.SaveChangesAsync();
        }
    }
}
