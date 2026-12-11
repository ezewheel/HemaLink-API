using Application.Interfaces;
using Application.Models.Requests;
using Application.Models.Responses;
using Domain.Interfaces;
using Domain.Interfaces.Repositories;
using Domain.Models;
using Domain.Models.Enums;

namespace Application
{
    public class RequesterService : IRequesterService
    {

        private readonly IBloodRequestRepository _requestRepository;
        private readonly IRequesterRepository _requesterRepository;
        private readonly IEmailService _emailService;
        private readonly IUnitOfWork _unitOfWork;
        public RequesterService(IBloodRequestRepository requestRepository, IRequesterRepository requesterRepository, IEmailService emailService, IUnitOfWork unitOfWork)
        {
            _requestRepository = requestRepository;
            _requesterRepository = requesterRepository;
            _emailService = emailService;
            _unitOfWork = unitOfWork;
        }

        public async Task<Result<BloodRequestResponseDto>> AddBloodRequestAsync(BloodRequestRequestDto dto, int id)
        {
            if (dto.TargetUnits <= 0)
                return Result<BloodRequestResponseDto>.Fail("Target units must be greater than zero.");
            if (dto.RequestDate < DateTime.UtcNow)
                return Result<BloodRequestResponseDto>.Fail("Request date cannot be in the past.");
            BloodRequest bloodRequest = new BloodRequest
            {
                RequesterId = id,
                BloodTypesNeeded = dto.BloodTypesNeeded?.ToList(),
                TargetUnits = dto.TargetUnits,
                Address = dto.Address,
                RemainingUnits = dto.TargetUnits,
                RequestDate = dto.RequestDate,
                RequestStatus = RequestStatus.Open
            };

            BloodRequest created = await _requestRepository.AddAsync(bloodRequest);

            Account requester = (await _requesterRepository.GetAsync(id))!;

            BloodRequestResponseDto responseDto = new BloodRequestResponseDto
            {
                RequestId = created.Id,
                RequesterName = requester!.Name,
                BloodTypesNeeded = created.BloodTypesNeeded?.Select(bt => bt.ToString()).ToList(),
                TargetUnits = created.TargetUnits,
                RemainingUnits = created.RemainingUnits,
                RequestDate = created.RequestDate,
                RequestStatus = created.RequestStatus.ToString(),
                Address = created.Address
            };

            return Result<BloodRequestResponseDto>.Ok(responseDto);
        }

        public async Task<Result<List<BloodRequestResponseDto>>> GetBloodRequestsByRequesterIdAsync(int requesterId, List<RequestStatus> statuses)
        {
            List<BloodRequest> bloodRequests = await _requestRepository
                .GetByRequesterIdAsync(requesterId, statuses);

            DateTime now = DateTime.UtcNow;
            List<BloodRequestResponseDto> response = bloodRequests.Select(br => new BloodRequestResponseDto
            {
                RequestId = br.Id,
                RequesterName = br.Requester!.Name,
                TargetUnits = br.TargetUnits,
                BloodTypesNeeded = br.BloodTypesNeeded?.Select(bt => bt.ToString()).ToList(),
                RemainingUnits = br.RemainingUnits,
                RequestStatus = br.GetCurrentStatus(now).ToString(),
                RequestDate = br.RequestDate,
                Address = br.Address,
            }).ToList();

            return Result<List<BloodRequestResponseDto>>.Ok(response);
        }

        public async Task<Result<BloodRequestResponseDto>> UpdateBloodRequestAsync(int requestId, int? requesterId, BloodRequestRequestDto bloodRequest, bool bypassOwnerCheck = false)
        {

            if (bloodRequest.TargetUnits <= 0)
                return Result<BloodRequestResponseDto>.Fail("Target units must be greater than zero.");
            if (bloodRequest.RequestDate < DateTime.UtcNow)
                return Result<BloodRequestResponseDto>.Fail("Request date cannot be in the past.");

            await using var transaction = await _unitOfWork.BeginTransactionAsync();
            await _requestRepository.LockForUpdateAsync(requestId);

            BloodRequest? existingRequest = await _requestRepository.GetByIdWithRequesterAsync(requestId);
            if (existingRequest == null)
                return Result<BloodRequestResponseDto>.Fail("Blood request not found.");
            if (existingRequest.RequestStatus is RequestStatus.Cancelled or RequestStatus.Expired || existingRequest.IsPast(DateTime.UtcNow))
                return Result<BloodRequestResponseDto>.Fail("Cannot update a cancelled or expired blood request.");
            if (!bypassOwnerCheck && existingRequest.RequesterId != requesterId)
                return Result<BloodRequestResponseDto>.Fail("Unauthorized to update this blood request.");

            int bookedUnits = existingRequest.TargetUnits - existingRequest.RemainingUnits;
            if (bloodRequest.TargetUnits < bookedUnits)
                return Result<BloodRequestResponseDto>.Fail($"Target units cannot be lower than the number of registered donors ({bookedUnits}).");

            existingRequest.BloodTypesNeeded = bloodRequest.BloodTypesNeeded?.ToList();
            existingRequest.RemainingUnits = bloodRequest.TargetUnits - bookedUnits;
            existingRequest.RequestStatus = existingRequest.RemainingUnits == 0 ? RequestStatus.Completed : RequestStatus.Open;
            existingRequest.TargetUnits = bloodRequest.TargetUnits;
            if (existingRequest.RequestStatus == RequestStatus.Expired && bloodRequest.RequestDate > DateTime.UtcNow)
                existingRequest.RequestStatus = RequestStatus.Open;
            existingRequest.Address = bloodRequest.Address;
            existingRequest.RequestDate = bloodRequest.RequestDate;
            BloodRequest updated = await _requestRepository.UpdateAsync(existingRequest);
            await _unitOfWork.CommitAsync();
            BloodRequestResponseDto responseDto = new BloodRequestResponseDto
            {
                RequestId = updated.Id,
                RequesterName = updated.Requester!.Name,
                BloodTypesNeeded = updated.BloodTypesNeeded?.Select(bt => bt.ToString()).ToList(),
                TargetUnits = updated.TargetUnits,
                RemainingUnits = updated.RemainingUnits,
                RequestDate = updated.RequestDate,
                RequestStatus = updated.RequestStatus.ToString(),
                Address = updated.Address
            };
            return Result<BloodRequestResponseDto>.Ok(responseDto);
        }

        public async Task<Result<BloodRequestResponseDto>> CancelBloodRequestAsync(int requestId, int? requesterId, bool bypassOwnerCheck = false)
        {
            await using var transaction = await _unitOfWork.BeginTransactionAsync();
            await _requestRepository.LockForUpdateAsync(requestId);

            BloodRequest? existingRequest = await _requestRepository.GetByIdWithRequesterAsync(requestId);
            if (existingRequest == null)
                return Result<BloodRequestResponseDto>.Fail("Blood request not found.");
            if (!bypassOwnerCheck && existingRequest.RequesterId != requesterId)
                return Result<BloodRequestResponseDto>.Fail("Unauthorized to delete this blood request.");
            if (existingRequest.RequestStatus is RequestStatus.Cancelled or RequestStatus.Expired || existingRequest.IsPast(DateTime.UtcNow))
                return Result<BloodRequestResponseDto>.Fail("Cannot cancel a cancelled or expired blood request.");

            existingRequest.RequestStatus = RequestStatus.Cancelled;
            BloodRequest updated = await _requestRepository.UpdateAsync(existingRequest);
            await _unitOfWork.CommitAsync();

            BloodRequest requestWithDonors = (await _requestRepository.GetByIdWithDonorsAndRequesterAsync(requestId))!;
            var emailTasks = requestWithDonors.Appointments
                .Where(a => !a.IsCancelled)
                .Select(a => _emailService.SendCancellationEmailAsync(
                    a.Donor.Email,
                    a.Donor.Name,
                    requestWithDonors.Requester.Name,
                    requestWithDonors.Address,
                    requestWithDonors.RequestDate))
                .ToList();

            await Task.WhenAll(emailTasks);

            BloodRequestResponseDto response = new BloodRequestResponseDto
            {
                RequestId = updated.Id,
                RequesterName = updated.Requester!.Name,
                BloodTypesNeeded = updated.BloodTypesNeeded?.Select(bt => bt.ToString()).ToList(),
                TargetUnits = updated.TargetUnits,
                RemainingUnits = updated.RemainingUnits,
                RequestDate = updated.RequestDate,
                RequestStatus = updated.RequestStatus.ToString(),
                Address = updated.Address
            };

            return Result<BloodRequestResponseDto>.Ok(response);
        }

        public async Task<Result<List<DonorResponseDto>>> GetDonorsFromBloodRequestAsync(int requestId, int? requesterId, bool bypassOwnerCheck = false)
        {
            BloodRequest? existingRequest = await _requestRepository.GetByIdWithRequesterAsync(requestId);
            if (existingRequest == null)
                return Result<List<DonorResponseDto>>.Fail("Blood request not found.");
            if (!bypassOwnerCheck && existingRequest.RequesterId != requesterId)
                return Result<List<DonorResponseDto>>.Fail("Unauthorized to view donors for this blood request.");

            BloodRequest? request = await _requestRepository.GetByIdWithDonorsAsync(requestId);
            if (request == null)
                return Result<List<DonorResponseDto>>.Fail("Blood request not found.");

            List<Donor> donors = request.Appointments.Where(a => a.IsCancelled == false).Select(a => a.Donor).ToList();
            List<DonorResponseDto> response = donors.Select(d => new DonorResponseDto
            {
                Name = d.Name,
                Email = d.Email,
                Phone = d.Phone
            }).ToList();
            return Result<List<DonorResponseDto>>.Ok(response);
        }

        public async Task<Result<List<DonorResponseDto>>> GetDonorsFromRequesterAsync(int requesterId)
        {
            List<Donor> donors = await _requesterRepository.GetDonorsByRequesterIdAsync(requesterId);
            List<DonorResponseDto> response = donors.Select(d => new DonorResponseDto
            {
                Name = d.Name,
                Email = d.Email,
                Phone = d.Phone
            }).ToList();
            return Result<List<DonorResponseDto>>.Ok(response);
        }

        public async Task MarkExpiredRequestsAsync()
        {
            await _requestRepository.ExpireOverdueAsync();
        }
    }
}
