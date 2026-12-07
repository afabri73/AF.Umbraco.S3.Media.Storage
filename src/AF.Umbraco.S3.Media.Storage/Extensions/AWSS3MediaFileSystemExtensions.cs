#nullable enable

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp.Web.DependencyInjection;
using System;
using Umbraco.Cms.Core.Configuration.Models;
using Umbraco.Cms.Infrastructure.DependencyInjection;
using Umbraco.Cms.Web.Common.ApplicationBuilder;

namespace AF.Umbraco.S3.Media.Storage.Extensions
{

    /// <summary>
    /// Provides extension methods to register the package as Umbraco media filesystem.
    /// </summary>
    public static class AWSS3MediaFileSystemExtensions
    {
        /// <summary>
        /// Registers an <see cref="IAWSS3FileSystem" /> and it's dependencies configured for media.
        /// </summary>
        /// <param name="builder">The <see cref="IUmbracoBuilder" />.</param>
        /// <returns>
        /// The <see cref="IUmbracoBuilder" />.
        /// </returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
        public static IUmbracoBuilder AddAWSS3MediaFileSystem(this IUmbracoBuilder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));

            builder.AddAWSS3FileSystem(AWSS3FileSystemOptions.MediaFileSystemName, "~/media",
                (options, provider) =>
                {
                    var globalSettingsOptions = provider.GetRequiredService<IOptions<GlobalSettings>>();
                    options.VirtualPath = globalSettingsOptions.Value.UmbracoMediaPath;
                });

            builder.Services.TryAddSingleton<AWSS3FileSystemMiddleware>();

            ConfigureImageSharp(builder.Services);

            builder.SetMediaFileSystem(provider => provider.GetRequiredService<IAWSS3FileSystemProvider>()
                .GetFileSystem(AWSS3FileSystemOptions.MediaFileSystemName));

            return builder;
        }

        internal static void ConfigureImageSharp(IServiceCollection services)
        {
            new AWSS3ImageSharpBuilder(services)
                .InsertProvider<AWSS3FileSystemImageProvider>(0)
                .SetCache<AWSS3FileSystemImageCache>()
                .SetCacheHash<AWSS3ScopedCacheHash>();
        }

        private sealed class AWSS3ImageSharpBuilder(IServiceCollection services) : IImageSharpBuilder
        {
            public IServiceCollection Services { get; } = services;
        }

        /// <summary>
        /// Registers a <see cref="IAWSS3FileSystem" /> and it's dependencies configured for media.
        /// </summary>
        /// <param name="builder">The <see cref="IUmbracoBuilder" />.</param>
        /// <param name="configure">An action used to configure the <see cref="AWSS3FileSystemOptions" />.</param>
        /// <returns>
        /// The <see cref="IUmbracoBuilder" />.
        /// </returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.</exception>
        public static IUmbracoBuilder AddAWSS3MediaFileSystem(this IUmbracoBuilder builder, Action<AWSS3FileSystemOptions> configure)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            if (configure == null) throw new ArgumentNullException(nameof(configure));

            AddAWSS3MediaFileSystem(builder);

            builder.Services
                .AddOptions<AWSS3FileSystemOptions>(AWSS3FileSystemOptions.MediaFileSystemName)
                .Configure(configure);

            return builder;
        }

        /// <summary>
        /// Registers a <see cref="IAWSS3FileSystem" /> and it's dependencies configured for media.
        /// </summary>
        /// <param name="builder">The <see cref="IUmbracoBuilder" />.</param>
        /// <param name="configure">An action used to configure the <see cref="AWSS3FileSystemOptions" />.</param>
        /// <returns>
        /// The <see cref="IUmbracoBuilder" />.
        /// </returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.</exception>
        public static IUmbracoBuilder AddAWSS3MediaFileSystem(this IUmbracoBuilder builder, Action<AWSS3FileSystemOptions, IServiceProvider> configure)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            if (configure == null) throw new ArgumentNullException(nameof(configure));

            AddAWSS3MediaFileSystem(builder);

            builder.Services
                .AddOptions<AWSS3FileSystemOptions>(AWSS3FileSystemOptions.MediaFileSystemName)
                .Configure(configure);

            return builder;
        }

        /// <summary>
        /// Adds the <see cref="AWSS3FileSystemMiddleware" />.
        /// </summary>
        /// <param name="builder">The <see cref="IUmbracoApplicationBuilderContext" />.</param>
        /// <returns>
        /// The <see cref="IUmbracoApplicationBuilderContext" />.
        /// </returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
        public static IUmbracoApplicationBuilderContext UseAWSS3MediaFileSystem(this IUmbracoApplicationBuilderContext builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));

            UseAWSS3MediaFileSystem(builder.AppBuilder);

            return builder;
        }

        /// <summary>
        /// Adds the <see cref="AWSS3FileSystemMiddleware" />.
        /// </summary>
        /// <param name="app">The <see cref="IApplicationBuilder" />.</param>
        /// <returns>
        /// The <see cref="IApplicationBuilder" />.
        /// </returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="app" /> is <see langword="null" />.</exception>
        public static IApplicationBuilder UseAWSS3MediaFileSystem(this IApplicationBuilder app)
        {
            if (app == null) throw new ArgumentNullException(nameof(app));

            app.UseMiddleware<AWSS3FileSystemMiddleware>();

            return app;
        }
    }
}
