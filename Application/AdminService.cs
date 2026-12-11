using Application.Interfaces;
using Application.Models.Requests;
using Application.Models.Responses;
using Domain.Interfaces;
using Domain.Interfaces.Repositories;
using Domain.Models;
using Domain.Models.Enums;

namespace Application
{
    public class AdminService : IAdminService
    {
        private readonly IAccountRepository<Account> _accountRepository;
        private readonly IBloodRequestRepository _bloodRequestRepository;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IEmailQueue _emailQueue;

        public AdminService(IAccountRepository<Account> accountRepository, IBloodRequestRepository bloodRequestRepository, IUnitOfWork unitOfWork, IEmailQueue emailQueue)
        {
            _accountRepository = accountRepository;
            _bloodRequestRepository = bloodRequestRepository;
            _unitOfWork = unitOfWork;
            _emailQueue = emailQueue;
        }

        public async Task<Result<AccountResponseDto>> RegisterModeratorAsync(ModeratorRegistrationRequestDto request)
        {
            Account? existingUser = await _accountRepository.GetAsync(request.Email);
            if (existingUser != null)
                return Result<AccountResponseDto>.Fail("This email is already used.");

            Staff user = new Staff
            {
                Name = request.Name,
                Email = request.Email,
                Password = BCrypt.Net.BCrypt.HashPassword(request.Password),
                Role = Role.Moderator
            };

            Account addedUser = await _accountRepository.AddAsync(user);

            AccountResponseDto response = new AccountResponseDto
            {
                Id = user.Id,
                Name = user.Name,
                Email = user.Email,
                Role = user.Role.ToString()
            };

            return Result<AccountResponseDto>.Ok(response);
        }

        public async Task<Result<AccountResponseDto>> PromoteModeratorAsync(ModeratorPromotionRequestDto request)
        {
            Account? user = await _accountRepository.GetAsync(request.Email);

            if (user == null)
                return Result<AccountResponseDto>.Fail("User not found.");

            if (user is not Staff staffUser)
                return Result<AccountResponseDto>.Fail("User is not a moderator.");

            if (staffUser.Role == Role.Admin)
                return Result<AccountResponseDto>.Fail("User is already admin.");

            staffUser.Role = Role.Admin;
            Account updatedUser = await _accountRepository.UpdateAsync(staffUser);

            AccountResponseDto response = new AccountResponseDto
            {
                Id = updatedUser.Id,
                Name = updatedUser.Name,
                Email = updatedUser.Email,
                Role = updatedUser.Role.ToString()
            };

            return Result<AccountResponseDto>.Ok(response);
        }

        public async Task<Result<List<AccountResponseDto>>> GetAllUsersAsync(Role? role)
        {
            List<Account> users = role.HasValue
                ? await _accountRepository.GetAllAsync(role.Value)
                : await _accountRepository.GetAllAsync();

            List<AccountResponseDto> response = users.Select(u => new AccountResponseDto
            {
                Id = u.Id,
                Name = u.Name,
                Email = u.Email,
                Role = u.Role.ToString()
            }).ToList();

            return Result<List<AccountResponseDto>>.Ok(response);
        }

        public async Task<Result<AccountResponseDto>> GetUserAsync(int id)
        {
            Account? user = await _accountRepository.GetAsync(id);

            if (user == null)
                return Result<AccountResponseDto>.Fail("User not found.");

            AccountResponseDto response = new AccountResponseDto
            {
                Id = user.Id,
                Name = user.Name,
                Email = user.Email,
                Role = user.Role.ToString()
            };

            return Result<AccountResponseDto>.Ok(response);
        }

        public async Task<Result<AccountResponseDto>> GetUserAsync(string email)
        {
            Account? user = await _accountRepository.GetAsync(email);

            if (user == null)
                return Result<AccountResponseDto>.Fail("User not found.");

            AccountResponseDto response = new AccountResponseDto
            {
                Id = user.Id,
                Name = user.Name,
                Email = user.Email,
                Role = user.Role.ToString()
            };

            return Result<AccountResponseDto>.Ok(response);
        }

        public async Task<Result<bool>> DeleteAccountAsync(int id, int currentId)
        {
            if (id == currentId)
                return Result<bool>.Fail("You cannot delete your own account.");

            await using var transaction = await _unitOfWork.BeginTransactionAsync();
            await _accountRepository.LockForUpdateAsync(id);

            Account? user = await _accountRepository.GetAsync(id);
            if (user == null)
                return Result<bool>.Fail("User not found.");

            user.IsActive = false;

            List<BloodRequest> cancelledRequests = user is Requester
                ? await _bloodRequestRepository.LockUpcomingByRequesterAsync(id)
                : new List<BloodRequest>();

            foreach (BloodRequest bloodRequest in cancelledRequests)
                bloodRequest.RequestStatus = RequestStatus.Cancelled;

            await _unitOfWork.SaveChangesAsync();
            await _unitOfWork.CommitAsync();

            foreach (BloodRequest bloodRequest in cancelledRequests)
                _emailQueue.EnqueueCancellationEmails(bloodRequest);

            return Result<bool>.Ok(true);
        }
    }
}
