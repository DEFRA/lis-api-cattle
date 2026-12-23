// <copyright file="MessagingServiceCollectionExtensionsTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Messaging;

using AWS.Messaging.Configuration;
using Defra.Livestock.Api.Messaging.Move;
using Defra.Livestock.Api.Messaging.Registration;
using Defra.Livestock.Messaging;
using Microsoft.Extensions.DependencyInjection;

public class MessagingServiceCollectionExtensionsTests
{
    [Fact]
    public void AddLivestockMessaging_CalledByEachModule_BuildsOneBusWithTheSharedSettingsOnce()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        services.AddLivestockMessaging(bus => bus.AddSQSPublisher<RegistrationBundleMessage>("https://sqs.test/registration", RegistrationBundleMessage.MessageType));
        services.AddLivestockMessaging(bus => bus.AddSQSPublisher<MoveBundleMessage>("https://sqs.test/move", MoveBundleMessage.MessageType));

        // Assert
        using var provider = services.BuildServiceProvider();
        var configuration = provider.GetRequiredService<IMessageConfiguration>();
        services.Where(d => d.ServiceType == typeof(IMessageConfiguration)).ShouldHaveSingleItem();
        configuration.GetPublisherMapping(typeof(RegistrationBundleMessage)).ShouldNotBeNull();
        configuration.GetPublisherMapping(typeof(MoveBundleMessage)).ShouldNotBeNull();
        configuration.SerializationCallbacks.ShouldHaveSingleItem();
        configuration.Source.ShouldBe(MessagingServiceCollectionExtensions.MessageSource);
    }
}
